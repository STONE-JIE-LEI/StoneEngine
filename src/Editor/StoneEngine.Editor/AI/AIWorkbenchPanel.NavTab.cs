using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ImGuiNET;
using Microsoft.Xna.Framework;
using StoneEngine.AI.Navigation;
using StoneEngine.Core;
using StoneEngine.Editor.UI;
using StoneEngine.Nodes;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.AI
{
    // 别名必须放 namespace 声明内：外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型。
    using ImGui = ImGuiNET.ImGui;

    /// <summary>AI 工作台：导航网格页（画布编辑 / A* 测试 / 从场景 TileMap 生成 / 保存）与画布绘制原语。</summary>
    public sealed partial class AIWorkbenchPanel
    {
        // 画布配色（ImDrawList 的 0xAABBGGRR 字面量）
        private const uint CanvasBgColor = 0xFF17171D;
        private const uint WalkableColor = 0xFF2E3A24;
        private const uint BlockedColor = 0xFF343496;
        private const uint CostTintColor = 0x303CC8FF;
        private const uint GridLineColor = 0x22FFFFFF;
        private const uint GridBorderColor = 0x88FFFFFF;
        private const uint HoverCellColor = 0xCCFFFFFF;
        private const uint PathShadowColor = 0x70000000;
        private const uint PathColor = 0xFF50DCFF;
        private const uint StartColor = 0xFF50E678;
        private const uint GoalColor = 0xFF5A5AFF;

        // ==================== 导航网格页 ====================

        /// <summary>导航网格页正文：资产行 / 网格配置行 / 工具行 / A* 选项行 / 画布 / 状态行。</summary>
        private void DrawNavTab()
        {
            // —— 第 1 行：资产 ——
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("资产");
            ImGui.SameLine();
            DrawAssetSelector("##nav_asset", ".ainav", _navUri, LoadNavGridAsset);
            ImGui.SameLine();
            if (ImGui.Button("新建")) NewNavGridAsset();
            ImGui.SameLine();
            ImGui.BeginDisabled(_grid == null);
            if (ImGui.Button("保存")) SaveNavGrid();
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (_navDirty) ImGui.TextColored(new NumVec4(1f, 0.72f, 0.3f, 1f), "未保存 *");
            else if (_grid != null) ImGui.TextDisabled("已保存");
            ImGui.SameLine();
            if (ImGui.Button("从场景 TileMap 生成")) GenerateNavFromScene();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("优先使用当前选中的 TileMap 节点；没有则取当前场景第一个 TileMap 节点。阻挡 = !TileMap.IsWalkable(x,y)。");

            if (_grid == null)
            {
                ImGui.Spacing();
                ImGui.TextDisabled("（还没有打开的 .ainav 导航网格资产）");
                ImGui.TextWrapped("点上方「新建」创建空白导航网格（20x12 全可走），或「从场景 TileMap 生成」；也可以在「内容」面板双击 .ainav / 检查器资源下拉的「编辑」按钮打开。");
                if (!string.IsNullOrEmpty(_navMessage))
                {
                    ImGui.Spacing();
                    EditorUiKit.StatusLine(_navMessage, _navMessageOk);
                }
                return;
            }

            NavGrid grid = _grid;

            // —— 第 2 行：网格配置 ——
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("宽");
            ImGui.SameLine();
            int width = grid.Width;
            ImGui.SetNextItemWidth(72f);
            if (ImGui.InputInt("##nav_width", ref width, 0, 0))
            {
                int newWidth = Math.Clamp(width, 1, 256);
                if (newWidth != grid.Width)
                {
                    grid.Resize(newWidth, grid.Height, preserve: true);
                    MarkNavEdited();
                    EnsureNavEndpoints();
                    SetNavMessage($"已调整尺寸为 {grid.Width}x{grid.Height}（未保存）", true);
                }
            }
            ImGui.SameLine();
            ImGui.TextUnformatted("高");
            ImGui.SameLine();
            int height = grid.Height;
            ImGui.SetNextItemWidth(72f);
            if (ImGui.InputInt("##nav_height", ref height, 0, 0))
            {
                int newHeight = Math.Clamp(height, 1, 256);
                if (newHeight != grid.Height)
                {
                    grid.Resize(grid.Width, newHeight, preserve: true);
                    MarkNavEdited();
                    EnsureNavEndpoints();
                    SetNavMessage($"已调整尺寸为 {grid.Width}x{grid.Height}（未保存）", true);
                }
            }
            ImGui.SameLine();
            ImGui.TextUnformatted("格子");
            ImGui.SameLine();
            float cellSize = grid.CellSize;
            ImGui.SetNextItemWidth(76f);
            if (ImGui.InputFloat("##nav_cellsize", ref cellSize, 0f, 0f, "%.1f"))
            {
                float clamped = Math.Clamp(cellSize, 1f, 512f);
                if (MathF.Abs(clamped - grid.CellSize) > 1e-4f)
                {
                    grid.CellSize = clamped;
                    MarkNavEdited();
                    _navStartSet = false;
                    _navGoalSet = false;
                    EnsureNavEndpoints();
                }
            }
            ImGui.SameLine();
            ImGui.TextUnformatted("原点X");
            ImGui.SameLine();
            float originX = grid.Origin.X;
            ImGui.SetNextItemWidth(76f);
            if (ImGui.InputFloat("##nav_originx", ref originX, 0f, 0f, "%.1f"))
            {
                float clampedOriginX = Math.Clamp(originX, -1000000f, 1000000f);
                if (MathF.Abs(clampedOriginX - grid.Origin.X) > 1e-4f)
                {
                    grid.Origin = new Vector2(clampedOriginX, grid.Origin.Y);
                    MarkNavEdited();
                    _navStartSet = false;
                    _navGoalSet = false;
                    EnsureNavEndpoints();
                }
            }
            ImGui.SameLine();
            ImGui.TextUnformatted("原点Y");
            ImGui.SameLine();
            float originY = grid.Origin.Y;
            ImGui.SetNextItemWidth(76f);
            if (ImGui.InputFloat("##nav_originy", ref originY, 0f, 0f, "%.1f"))
            {
                float clampedOriginY = Math.Clamp(originY, -1000000f, 1000000f);
                if (MathF.Abs(clampedOriginY - grid.Origin.Y) > 1e-4f)
                {
                    grid.Origin = new Vector2(grid.Origin.X, clampedOriginY);
                    MarkNavEdited();
                    _navStartSet = false;
                    _navGoalSet = false;
                    EnsureNavEndpoints();
                }
            }
            ImGui.SameLine();
            bool allowDiagonal = grid.AllowDiagonal;
            if (ImGui.Checkbox("允许对角", ref allowDiagonal))
            {
                grid.AllowDiagonal = allowDiagonal;
                MarkNavEdited();
            }
            ImGui.SameLine();
            bool preventCorner = grid.PreventCornerCutting;
            if (ImGui.Checkbox("禁止切角", ref preventCorner))
            {
                grid.PreventCornerCutting = preventCorner;
                MarkNavEdited();
            }

            // —— 第 3 行：工具 + 起终点 ——
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("工具");
            ImGui.SameLine();
            ImGui.RadioButton("绘制障碍", ref _navTool, 0);
            ImGui.SameLine();
            ImGui.RadioButton("擦除", ref _navTool, 1);
            ImGui.SameLine();
            ImGui.RadioButton("设起点", ref _navTool, 2);
            ImGui.SameLine();
            ImGui.RadioButton("设终点", ref _navTool, 3);
            ImGui.SameLine();
            ImGui.TextDisabled("左键点击/拖动画布编辑；起点/终点点击一次");

            // —— 第 4 行：A* 选项 ——
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("A* 选项");
            ImGui.SameLine();
            bool allowPartial = _pathOptions.AllowPartialPath;
            if (ImGui.Checkbox("允许部分路径", ref allowPartial))
            {
                _pathOptions.AllowPartialPath = allowPartial;
                ClearPathResult();
            }
            ImGui.SameLine();
            bool smoothPath = _pathOptions.SmoothPath;
            if (ImGui.Checkbox("平滑路径", ref smoothPath))
            {
                _pathOptions.SmoothPath = smoothPath;
                ClearPathResult();
            }
            ImGui.SameLine();
            ImGui.TextUnformatted("权重");
            ImGui.SameLine();
            float weight = _pathOptions.HeuristicWeight;
            ImGui.SetNextItemWidth(64f);
            if (ImGui.InputFloat("##nav_weight", ref weight, 0f, 0f, "%.2f"))
            {
                _pathOptions.HeuristicWeight = MathF.Max(1f, weight);
                ClearPathResult();
            }
            ImGui.SameLine();
            ImGui.TextUnformatted("最大展开");
            ImGui.SameLine();
            int maxExpanded = _pathOptions.MaxExpandedNodes;
            ImGui.SetNextItemWidth(80f);
            if (ImGui.InputInt("##nav_maxexpanded", ref maxExpanded, 0, 0))
            {
                _pathOptions.MaxExpandedNodes = Math.Max(0, maxExpanded);
                ClearPathResult();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("0 = 不限；超出预算返回 BudgetExceeded（测试预算/部分路径用）。");
            ImGui.SameLine();
            ImGui.BeginDisabled(_grid == null);
            if (ImGui.Button("计算路径")) RunPathTest();
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(_lastPath == null);
            if (ImGui.Button("清空路径")) ClearPathResult();
            ImGui.EndDisabled();

            // —— 画布 + 状态行 ——
            float availY = ImGui.GetContentRegionAvail().Y;
            float statusH = ImGui.GetTextLineHeightWithSpacing() * 2f + 10f;
            float canvasH = MathF.Max(150f, availY - statusH);
            ImGui.BeginChild("##nav_canvas_host", new NumVec2(0f, canvasH), ImGuiChildFlags.Borders,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            try
            {
                DrawNavCanvas();
            }
            finally
            {
                ImGui.EndChild();
            }

            // 状态行 1：A* 结果 / 提示
            if (_lastPath != null)
            {
                ImGui.TextColored(_lastPath.Success ? new NumVec4(0.45f, 0.85f, 0.5f, 1f) : new NumVec4(0.95f, 0.72f, 0.35f, 1f),
                    FormatPathStatus(_lastPath));
            }
            else if (!string.IsNullOrEmpty(_pathMessage))
            {
                EditorUiKit.StatusLine(_pathMessage, _pathMessageOk);
            }
            else
            {
                ImGui.TextDisabled("A*: 尚未计算（点「计算路径」；默认起点 = 首个可走格中心，终点 = 最后一个可走格中心）");
            }
            // 状态行 2：消息 / 网格摘要
            if (!string.IsNullOrEmpty(_navMessage))
            {
                EditorUiKit.StatusLine(_navMessage, _navMessageOk);
            }
            else
            {
                ImGui.TextDisabled($"可走 {grid.WalkableCount} / 阻挡 {grid.BlockedCount} | 版本 v{grid.Version} | " +
                    $"起点 ({_navStart.X.ToString("0.#", CultureInfo.InvariantCulture)}, {_navStart.Y.ToString("0.#", CultureInfo.InvariantCulture)}) " +
                    $"终点 ({_navGoal.X.ToString("0.#", CultureInfo.InvariantCulture)}, {_navGoal.Y.ToString("0.#", CultureInfo.InvariantCulture)})");
            }
        }

        /// <summary>画布交互与绘制（导航网格页）：格绘制/路径/起终点标记/悬停格/鼠标编辑。</summary>
        private void DrawNavCanvas()
        {
            _navCanvasDrawn = true;
            NavGrid? grid = _grid;
            NumVec2 canvasMin = ImGui.GetCursorScreenPos();
            NumVec2 canvasSize = ImGui.GetContentRegionAvail();
            if (canvasSize.X < 24f || canvasSize.Y < 24f || grid == null)
            {
                ImGui.Dummy(new NumVec2(24f, 24f));
                return;
            }
            ImGui.InvisibleButton("##nav_canvas_btn", canvasSize);
            bool hovered = ImGui.IsItemHovered();
            bool clicked = ImGui.IsItemClicked(ImGuiMouseButton.Left);
            bool mouseDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
            NumVec2 mouse = ImGui.GetIO().MousePos;
            var dl = ImGui.GetWindowDrawList();
            GridCanvasView view = ComputeGridView(canvasMin, canvasSize, grid.Origin,
                grid.Width * grid.CellSize, grid.Height * grid.CellSize);

            bool hasHoverCell = false;
            int hx = 0, hy = 0;
            if (hovered && grid.Width > 0 && grid.Height > 0)
            {
                Vector2 world = view.PxToWorld(mouse);
                if (grid.TryWorldToCell(world, out hx, out hy) && grid.InBounds(hx, hy)) hasHoverCell = true;
            }

            // 输入先于绘制：本帧编辑立刻反映到画面
            if (hasHoverCell)
            {
                if (_navTool == 2 || _navTool == 3)
                {
                    if (clicked) SetNavEndpoint(_navTool == 2, hx, hy);
                }
                else if (mouseDown && !clicked)
                {
                    bool wantWalkable = _navTool == 1;
                    if (grid.IsWalkable(hx, hy) != wantWalkable)
                    {
                        grid.SetWalkable(hx, hy, wantWalkable);
                        MarkNavEdited();
                        SetNavMessage(wantWalkable ? $"已擦除格 ({hx},{hy}) 的障碍（未保存）" : $"已绘制阻挡格 ({hx},{hy})（未保存）", true);
                    }
                }
                else if (clicked && _navTool <= 1)
                {
                    bool wantWalkable = _navTool == 1;
                    if (grid.IsWalkable(hx, hy) != wantWalkable)
                    {
                        grid.SetWalkable(hx, hy, wantWalkable);
                        MarkNavEdited();
                        SetNavMessage(wantWalkable ? $"已擦除格 ({hx},{hy}) 的障碍（未保存）" : $"已绘制阻挡格 ({hx},{hy})（未保存）", true);
                    }
                }
            }
            else if (clicked && (_navTool == 2 || _navTool == 3))
            {
                SetNavMessage("请点击网格内的格子来设置起点/终点", false);
            }

            DrawGridCells(dl, view, grid, drawCosts: true);
            if (_lastPath is { } path && path.Success) DrawPathPolyline(dl, view, path.Points, PathColor, 2.4f);
            if (_navStartSet) DrawMarker(dl, view, _navStart, StartColor, "起");
            if (_navGoalSet) DrawMarker(dl, view, _navGoal, GoalColor, "终");
            if (hasHoverCell && grid.Width > 0)
            {
                NumVec2 a = view.WorldToPx(grid.CellToWorld(hx, hy));
                float cellPx = grid.CellSize * view.Scale;
                dl.AddRect(a, new NumVec2(a.X + cellPx, a.Y + cellPx), HoverCellColor, 0f, ImDrawFlags.None, 1.6f);
            }

            string toolHint = _navTool switch { 0 => "绘制障碍", 1 => "擦除", 2 => "设起点", 3 => "设终点", _ => "" };
            var lines = new List<string>(3)
            {
                $"工具：{toolHint}",
                hasHoverCell ? $"格 ({hx},{hy}) {(grid.IsWalkable(hx, hy) ? "可走" : "阻挡")}" : "移动鼠标查看格子",
            };
            if (_lastPath != null) lines.Add($"路径：{_lastPath.Status}（{_lastPath.Points.Count} 点 / {_lastPath.Cells.Count} 格）");
            DrawCanvasInfoBox(dl, new NumVec2(canvasMin.X + 10f, canvasMin.Y + 8f), lines);
        }

        /// <summary>清空 A* 结果与状态提示（修改网格/端点/选项时调用）。</summary>
        private void ClearPathResult()
        {
            _lastPath = null;
            _pathMessage = null;
            _pathMessageOk = true;
        }

        /// <summary>标记导航网格被修改：置脏并清空旧路径结果（不改变消息）。</summary>
        private void MarkNavEdited()
        {
            _navDirty = true;
            ClearPathResult();
        }

        /// <summary>
        /// 设置起点/终点（任意格均可，含阻挡格 —— A* 会把被挡端点吸附到最近可走格并报告 StartSnapped/GoalSnapped；
        /// 起点/终点是编辑期测试状态，不写入 .ainav，不置脏）。
        /// </summary>
        private void SetNavEndpoint(bool isStart, int cellX, int cellY)
        {
            NavGrid? grid = _grid;
            if (grid == null || !grid.InBounds(cellX, cellY)) return;
            Vector2 center = grid.CellCenter(cellX, cellY);
            bool blocked = !grid.IsWalkable(cellX, cellY);
            if (isStart)
            {
                _navStart = center;
                _navStartSet = true;
            }
            else
            {
                _navGoal = center;
                _navGoalSet = true;
            }
            ClearPathResult();
            string label = isStart ? "起点" : "终点";
            SetNavMessage(blocked
                ? $"{label}已设在阻挡格 ({cellX},{cellY})：计算路径时 A* 会吸附到最近可走格"
                : $"{label}已设为格 ({cellX},{cellY}) 中心", true);
        }

        /// <summary>
        /// 补齐默认起终点：未设置或已越界时，起点 = 首个可走格中心（按 y 小优先、x 小优先），
        /// 终点 = 最后一个可走格中心（y 大优先、x 大优先）；阻挡格上的已设端点保留（A* 会吸附并报告 StartSnapped/GoalSnapped）。
        /// </summary>
        private void EnsureNavEndpoints()
        {
            NavGrid? grid = _grid;
            if (grid == null || grid.WalkableCount == 0)
            {
                if (grid == null) { _navStartSet = false; _navGoalSet = false; }
                else if (grid.WalkableCount == 0) { _navStartSet = false; _navGoalSet = false; }
                return;
            }
            bool startValid = _navStartSet && grid.TryWorldToCell(_navStart, out int sx, out int sy) && grid.InBounds(sx, sy);
            if (!startValid)
            {
                if (TryFirstWalkableCenter(out Vector2 first)) { _navStart = first; _navStartSet = true; }
                else _navStartSet = false;
            }
            bool goalValid = _navGoalSet && grid.TryWorldToCell(_navGoal, out int gx, out int gy) && grid.InBounds(gx, gy);
            if (!goalValid)
            {
                if (TryLastWalkableCenter(out Vector2 last)) { _navGoal = last; _navGoalSet = true; }
                else _navGoalSet = false;
            }
        }

        /// <summary>首个可走格中心（y 小优先、x 小优先）；没有可走格返回 false。</summary>
        private bool TryFirstWalkableCenter(out Vector2 center)
        {
            NavGrid? grid = _grid;
            if (grid != null)
            {
                for (int y = 0; y < grid.Height; y++)
                {
                    for (int x = 0; x < grid.Width; x++)
                    {
                        if (!grid.IsWalkable(x, y)) continue;
                        center = grid.CellCenter(x, y);
                        return true;
                    }
                }
            }
            center = default;
            return false;
        }

        /// <summary>最后一个可走格中心（y 大优先、x 大优先）；没有可走格返回 false。</summary>
        private bool TryLastWalkableCenter(out Vector2 center)
        {
            NavGrid? grid = _grid;
            if (grid != null)
            {
                for (int y = grid.Height - 1; y >= 0; y--)
                {
                    for (int x = grid.Width - 1; x >= 0; x--)
                    {
                        if (!grid.IsWalkable(x, y)) continue;
                        center = grid.CellCenter(x, y);
                        return true;
                    }
                }
            }
            center = default;
            return false;
        }

        /// <summary>
        /// <b>A* 测试</b>：用当前起点/终点与选项调用 <see cref="AStarPathfinder.FindPath"/>，更新 <see cref="LastPath"/> 与状态行。
        /// <para>起点/终点未设置时自动补默认值；网格为空或无可走格返回 false（不抛异常）。</para>
        /// </summary>
        /// <returns>路径成功（Found 或 Partial）返回 true；否则 false。</returns>
        public bool RunPathTest()
        {
            NavGrid? grid = _grid;
            if (grid == null)
            {
                _lastPath = null;
                _pathMessage = "没有可测试的导航网格（请先打开或新建 .ainav）";
                _pathMessageOk = false;
                return false;
            }
            EnsureNavEndpoints();
            if (!_navStartSet || !_navGoalSet)
            {
                _lastPath = null;
                _pathMessage = "网格没有可走格，无法计算路径";
                _pathMessageOk = false;
                return false;
            }
            NavPath path;
            try
            {
                path = AStarPathfinder.FindPath(grid, _navStart, _navGoal, _pathOptions);
            }
            catch (Exception ex)
            {
                _lastPath = null;
                _pathMessage = $"A* 测试异常：{ex.GetType().Name}: {ex.Message}";
                _pathMessageOk = false;
                return false;
            }
            _lastPath = path;
            _pathMessage = null;
            _pathMessageOk = path.Success;
            return path.Success;
        }

        /// <summary>保存当前导航网格到 <see cref="NavGridAssetIO.SaveToFile"/>；成功后 RefreshCatalog + rm.Invalidate。</summary>
        private bool SaveNavGrid()
        {
            NavGrid? grid = _grid;
            if (grid == null)
            {
                SetNavMessage("没有可保存的导航网格（请先打开或新建 .ainav）", false);
                return false;
            }
            string? uri = _navUri;
            if (string.IsNullOrEmpty(uri))
            {
                if (_app.Project == null)
                {
                    SetNavMessage("需要先创建或打开工程才能保存导航网格", false);
                    return false;
                }
                uri = AllocateAssetPath("NavGrid", ".ainav");
                _navUri = uri;
            }
            string assetName = AssetNameFromUri(uri);
            try
            {
                string? dir = Path.GetDirectoryName(uri);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                NavGridAssetIO.SaveToFile(uri, grid, assetName);
            }
            catch (Exception ex)
            {
                SetNavMessage($"保存失败：{ex.GetType().Name}: {ex.Message}", false);
                DebugLog.Error("[AI 工作台] 保存导航网格失败", ex);
                return false;
            }
            _navDirty = false;
            try
            {
                _app.RefreshCatalog();
                _app.GetService<IResourceManager>()?.Invalidate(assetName);
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[AI 工作台] 保存后刷新目录/缓存失败：{ex.Message}");
            }
            _lastError = null;
            SetNavMessage($"已保存 {assetName}（{grid.Width}x{grid.Height}，可走 {grid.WalkableCount} / 阻挡 {grid.BlockedCount}）", true);
            return true;
        }

        /// <summary>从当前场景的 TileMap 生成导航网格：选中节点优先，否则取当前场景第一个 TileMap 节点。</summary>
        private void GenerateNavFromScene()
        {
            StoneEngine.Tilemap.TileMap? map = null;
            string source = string.Empty;
            if (_app.SelectedNodeGuid is Guid selectedGuid
                && _app.FindLiveNode(selectedGuid) is StoneEngine.Tilemap.TileMap selectedMap)
            {
                map = selectedMap;
                source = $"选中节点「{selectedMap.Name}」";
            }
            if (map == null && _app.EditScene is { } scene)
            {
                foreach (Node node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
                {
                    if (node is not StoneEngine.Tilemap.TileMap candidate) continue;
                    map = candidate;
                    source = $"场景节点「{candidate.Name}」";
                    break;
                }
            }
            if (map == null)
            {
                SetNavMessage("当前场景没有 TileMap 节点：请先选中或添加 TileMap 节点再生成导航网格", false);
                return;
            }
            NavGrid built;
            try
            {
                built = NavGridBuilder.FromTileMap(map,
                    allowDiagonal: _grid?.AllowDiagonal ?? true,
                    preventCornerCutting: _grid?.PreventCornerCutting ?? true);
            }
            catch (Exception ex)
            {
                SetNavMessage($"从 TileMap 生成失败：{ex.Message}", false);
                DebugLog.Warn($"[AI 工作台] 从 TileMap 生成导航网格失败：{ex.Message}");
                return;
            }
            string? uri = _navUri;
            if (string.IsNullOrEmpty(uri) && _app.Project != null)
                uri = AllocateAssetPath("NavGrid", ".ainav");
            _grid = built;
            _navUri = uri;
            _navDirty = true;
            _navTool = 0;
            _navStartSet = false;
            _navGoalSet = false;
            ClearPathResult();
            _chaseAgent = null;
            _chaseLastStep = null;
            _chasePlaying = false;
            EnsureNavEndpoints();
            string target = string.IsNullOrEmpty(uri) ? "（未指定保存路径：请先打开工程后保存）" : $"（未保存，点「保存」写入 {AssetNameFromUri(uri)}）";
            SetNavMessage($"已从{source}生成 {built.Width}x{built.Height} 网格（{built.WalkableCount} 可走 / {built.BlockedCount} 阻挡）{target}", true);
        }

        // ==================== 画布公共原语（导航页与追击页共用） ====================

        /// <summary>画布世界→屏幕映射（格网按比例适配画布并居中）。</summary>
        private readonly struct GridCanvasView
        {
            /// <summary>画布矩形左上角（屏幕坐标）。</summary>
            public readonly NumVec2 Min;
            /// <summary>画布矩形尺寸。</summary>
            public readonly NumVec2 Size;
            /// <summary>世界原点（<c>WorldOrigin</c>）在屏幕上的位置。</summary>
            public readonly NumVec2 OriginPx;
            /// <summary>每世界单位对应的像素数。</summary>
            public readonly float Scale;
            /// <summary>画布覆盖的世界区域左上角。</summary>
            public readonly Vector2 WorldOrigin;

            /// <summary>构造映射。</summary>
            public GridCanvasView(NumVec2 min, NumVec2 size, NumVec2 originPx, float scale, Vector2 worldOrigin)
            {
                Min = min;
                Size = size;
                OriginPx = originPx;
                Scale = scale;
                WorldOrigin = worldOrigin;
            }

            /// <summary>世界坐标 → 屏幕坐标。</summary>
            public NumVec2 WorldToPx(Vector2 world) => new(
                OriginPx.X + (world.X - WorldOrigin.X) * Scale,
                OriginPx.Y + (world.Y - WorldOrigin.Y) * Scale);

            /// <summary>屏幕坐标 → 世界坐标。</summary>
            public Vector2 PxToWorld(NumVec2 px) => new(
                WorldOrigin.X + (px.X - OriginPx.X) / Scale,
                WorldOrigin.Y + (px.Y - OriginPx.Y) / Scale);
        }

        /// <summary>按世界矩形适配画布（留边 + 居中 + 合理缩放上下限）。</summary>
        private static GridCanvasView ComputeGridView(NumVec2 canvasMin, NumVec2 canvasSize, Vector2 worldOrigin,
            float worldWidth, float worldHeight)
        {
            const float pad = 14f;
            float w = MathF.Max(1e-3f, worldWidth);
            float h = MathF.Max(1e-3f, worldHeight);
            float availW = MathF.Max(8f, canvasSize.X - pad * 2f);
            float availH = MathF.Max(8f, canvasSize.Y - pad * 2f);
            float scale = Math.Clamp(MathF.Min(availW / w, availH / h), 0.02f, 128f);
            float drawW = w * scale;
            float drawH = h * scale;
            float originX = canvasMin.X + pad + (availW - drawW) * 0.5f;
            float originY = canvasMin.Y + pad + (availH - drawH) * 0.5f;
            return new GridCanvasView(canvasMin, canvasSize, new NumVec2(originX, originY), scale, worldOrigin);
        }

        /// <summary>绘制网格底图：可走底色 + 阻挡格红 + 额外代价黄 + 网格线 + 边框（<paramref name="grid"/> 为 null 时只铺底色）。</summary>
        private static void DrawGridCells(ImDrawListPtr dl, GridCanvasView view, NavGrid? grid, bool drawCosts)
        {
            dl.AddRectFilled(view.Min, view.Min + view.Size, CanvasBgColor);
            if (grid == null || grid.Width <= 0 || grid.Height <= 0) return;
            NumVec2 gridMin = view.WorldToPx(grid.Origin);
            NumVec2 gridMax = view.WorldToPx(new Vector2(grid.Origin.X + grid.Width * grid.CellSize, grid.Origin.Y + grid.Height * grid.CellSize));
            dl.AddRectFilled(gridMin, gridMax, WalkableColor);
            float cellPx = grid.CellSize * view.Scale;
            for (int y = 0; y < grid.Height; y++)
            {
                float py = gridMin.Y + y * cellPx;
                for (int x = 0; x < grid.Width; x++)
                {
                    float px = gridMin.X + x * cellPx;
                    if (!grid.IsWalkable(x, y))
                    {
                        dl.AddRectFilled(new NumVec2(px, py), new NumVec2(px + cellPx, py + cellPx), BlockedColor);
                    }
                    else if (drawCosts && grid.GetExtraCost(x, y) > 0f)
                    {
                        dl.AddRectFilled(new NumVec2(px, py), new NumVec2(px + cellPx, py + cellPx), CostTintColor);
                    }
                }
            }
            if (cellPx >= 4f)
            {
                for (int x = 0; x <= grid.Width; x++)
                {
                    float px = gridMin.X + x * cellPx;
                    dl.AddLine(new NumVec2(px, gridMin.Y), new NumVec2(px, gridMax.Y), GridLineColor, 1f);
                }
                for (int y = 0; y <= grid.Height; y++)
                {
                    float py = gridMin.Y + y * cellPx;
                    dl.AddLine(new NumVec2(gridMin.X, py), new NumVec2(gridMax.X, py), GridLineColor, 1f);
                }
            }
            dl.AddRect(gridMin, gridMax, GridBorderColor, 0f, ImDrawFlags.None, 1.6f);
        }

        /// <summary>绘制路径折线（先画深色描边再画亮色线，保证在任何底色上可见）；点数不足 2 时只画一个点。</summary>
        private static void DrawPathPolyline(ImDrawListPtr dl, GridCanvasView view, IReadOnlyList<Vector2>? points,
            uint color, float thickness)
        {
            if (points == null || points.Count == 0) return;
            if (points.Count == 1)
            {
                NumVec2 only = view.WorldToPx(points[0]);
                dl.AddCircleFilled(only, 3f, color, 12);
                return;
            }
            // 第一遍：深色描边
            NumVec2 prev = view.WorldToPx(points[0]);
            for (int i = 1; i < points.Count; i++)
            {
                NumVec2 cur = view.WorldToPx(points[i]);
                dl.AddLine(prev, cur, PathShadowColor, thickness + 2.4f);
                prev = cur;
            }
            // 第二遍：亮色主线 + 路点圆点
            prev = view.WorldToPx(points[0]);
            dl.AddCircleFilled(prev, thickness + 1.2f, color, 16);
            for (int i = 1; i < points.Count; i++)
            {
                NumVec2 cur = view.WorldToPx(points[i]);
                dl.AddLine(prev, cur, color, thickness);
                dl.AddCircleFilled(cur, thickness + 0.6f, color, 16);
                prev = cur;
            }
        }

        /// <summary>绘制起点/终点标记：圆形底色 + 白色描边 + 单字标签（「起」/「终」，字体含中文）。</summary>
        private static void DrawMarker(ImDrawListPtr dl, GridCanvasView view, Vector2 world, uint fill, string label)
        {
            NumVec2 c = view.WorldToPx(world);
            const float radius = 10f;
            dl.AddCircleFilled(c, radius + 1.5f, 0xE0000000, 24);
            dl.AddCircleFilled(c, radius, fill, 24);
            dl.AddCircle(c, radius + 1.5f, 0xFFFFFFFF, 24, 1.4f);
            NumVec2 ts = ImGui.CalcTextSize(label);
            dl.AddText(new NumVec2(c.X - ts.X * 0.5f, c.Y - ts.Y * 0.5f), 0xFFFFFFFF, label);
        }

        /// <summary>画布信息框（半透明黑底 + 细边框 + 若干行文本）；<paramref name="alignRight"/> 时 <paramref name="pos"/> 为右边缘坐标（右对齐）。</summary>
        private static void DrawCanvasInfoBox(ImDrawListPtr dl, NumVec2 pos, IReadOnlyList<string> lines, bool alignRight = false)
        {
            if (lines == null || lines.Count == 0) return;
            float lineH = ImGui.GetTextLineHeightWithSpacing();
            float textW = 0f;
            for (int i = 0; i < lines.Count; i++) textW = MathF.Max(textW, ImGui.CalcTextSize(lines[i]).X);
            const float padX = 8f;
            const float padY = 5f;
            float boxW = textW + padX * 2f;
            float boxH = lines.Count * lineH + padY * 2f;
            if (alignRight) pos = new NumVec2(pos.X - boxW, pos.Y);
            NumVec2 max = new(pos.X + boxW, pos.Y + boxH);
            dl.AddRectFilled(pos, max, 0xC0000000, 4f);
            dl.AddRect(pos, max, 0x40FFFFFF, 4f);
            for (int i = 0; i < lines.Count; i++)
                dl.AddText(new NumVec2(pos.X + padX, pos.Y + padY + i * lineH), 0xFFE8E8E8, lines[i]);
        }

        /// <summary>A* 状态行文本：status / cost / expanded / cells / points / partial / 吸附 / 错误。</summary>
        private static string FormatPathStatus(NavPath path)
        {
            var sb = new System.Text.StringBuilder(96);
            sb.Append("A*: ").Append(path.Status);
            sb.Append(" | cost ").Append(path.Cost.ToString("0.00", CultureInfo.InvariantCulture));
            sb.Append(" | expanded ").Append(path.ExpandedNodes);
            sb.Append(" | cells ").Append(path.Cells.Count);
            sb.Append(" | points ").Append(path.Points.Count);
            if (path.IsPartial) sb.Append(" | partial");
            if (path.StartSnapped) sb.Append(" | 起点已吸附");
            if (path.GoalSnapped) sb.Append(" | 终点已吸附");
            if (!string.IsNullOrEmpty(path.Error)) sb.Append(" | ").Append(path.Error);
            return sb.ToString();
        }
    }
}
