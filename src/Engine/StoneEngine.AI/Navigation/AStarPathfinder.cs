using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI.Navigation
{
    /// <summary>
    /// A* 网格寻路。
    /// <para>支持 4/8 邻域、对角切角规则、地形额外代价（进入目标格的代价 = 基础步长 × (1 + extraCost)）、
    /// 启发函数与权重、展开节点预算、部分路径、被挡/越界起点终点吸附、同格快速返回与确定性 tie-break。</para>
    /// <para>路径代价：直走 = CellSize × destCost，对角 = √2 × CellSize × destCost；<see cref="NavPath.Cost"/> 为最终折线世界长度。</para>
    /// <para><b>4 邻域与平滑</b>：当有效 <c>AllowDiagonal=false</c>（网格配置或选项覆盖）时，即使 <see cref="PathfindingOptions.SmoothPath"/> 为 true 也不执行对角拉直，
    /// 返回格中心折线（Cost = 4 邻域步长之和 = 折线世界长度）；8 邻域下 SmoothPath 才执行视线拉直。</para>
    /// </summary>
    public static class AStarPathfinder
    {
        private const double Sqrt2 = 1.4142135623730950488016887242097;

        // 邻居声明顺序（确定性 tie-break 与部分路径候选都依赖它）：先 4 正向（E、S、W、N），再 4 对角（SE、SW、NE、NW）。
        private static readonly (int Dx, int Dy)[] CardinalOffsets = { (1, 0), (0, 1), (-1, 0), (0, -1) };
        private static readonly (int Dx, int Dy)[] DiagonalOffsets = { (1, 1), (-1, 1), (1, -1), (-1, -1) };

        /// <summary>
        /// 在世界坐标下寻路。
        /// <para>起点/终点所在格不可走或越界时，在 <see cref="PathfindingOptions.NearestWalkableSearchRadius"/> 内吸附到最近可走格；
        /// 找不到则分别返回 <see cref="NavPathStatus.InvalidStart"/> / <see cref="NavPathStatus.InvalidGoal"/>。</para>
        /// </summary>
        /// <param name="grid">导航网格（null 返回 <see cref="NavPathStatus.InvalidGrid"/>）。</param>
        /// <param name="start">起点世界坐标（未吸附时作为路径首点）。</param>
        /// <param name="goal">终点世界坐标（未吸附时作为路径末点）。</param>
        /// <param name="options">寻路选项；null 使用默认选项（沿用网格配置）。注意：有效 AllowDiagonal=false 时不做对角拉直（SmoothPath 不生效）。</param>
        /// <returns>寻路结果（永不为 null）。</returns>
        public static NavPath FindPath(NavGrid grid, Vector2 start, Vector2 goal, PathfindingOptions? options = null)
        {
            options ??= new PathfindingOptions();
            if (grid == null)
            {
                return NavPath.CreateFailure(NavPathStatus.InvalidGrid, start, goal, 0, false, false, 0, "导航网格为空（null）。");
            }
            if (grid.Width <= 0 || grid.Height <= 0 || !float.IsFinite(grid.CellSize) || grid.CellSize <= 0f)
            {
                return NavPath.CreateFailure(NavPathStatus.InvalidGrid, start, goal, 0, false, false, 0, "导航网格尺寸或格大小无效。");
            }

            int gridVersion = grid.Version;
            bool allowDiagonal = options.AllowDiagonal ?? grid.AllowDiagonal;
            bool preventCornerCutting = options.PreventCornerCutting ?? grid.PreventCornerCutting;
            HeuristicMode heuristicMode = options.Heuristic;
            double heuristicWeight = float.IsFinite(options.HeuristicWeight) ? Math.Max(1.0, options.HeuristicWeight) : 1.0;
            int radius = options.NearestWalkableSearchRadius < 0 ? 0 : options.NearestWalkableSearchRadius;
            int budget = options.MaxExpandedNodes > 0 ? options.MaxExpandedNodes : 0;
            bool allowPartial = options.AllowPartialPath;
            bool smooth = options.SmoothPath;
            int maxSmoothIterations = options.MaxSmoothIterations;

            if (!TryResolveEndpoint(grid, start, radius, out int startX, out int startY, out Vector2 startPoint, out bool startSnapped))
            {
                return NavPath.CreateFailure(NavPathStatus.InvalidStart, start, goal, gridVersion, false, false, 0,
                    $"起点 ({start.X:0.###}, {start.Y:0.###}) 所在格不可走或越界，且在 {radius} 格半径内找不到可走格。");
            }
            if (!TryResolveEndpoint(grid, goal, radius, out int goalX, out int goalY, out Vector2 goalPoint, out bool goalSnapped))
            {
                return NavPath.CreateFailure(NavPathStatus.InvalidGoal, start, goal, gridVersion, startSnapped, false, 0,
                    $"终点 ({goal.X:0.###}, {goal.Y:0.###}) 所在格不可走或越界，且在 {radius} 格半径内找不到可走格。");
            }

            // 起点终点同格：直接 Found，Points = [起点, 终点]（吸附时取吸附格中心），Cells 含该格。
            if (startX == goalX && startY == goalY)
            {
                var samePoints = new List<Vector2>(2) { startPoint, goalPoint };
                var sameCells = new List<(int X, int Y)>(1) { (startX, startY) };
                float sameCost = (float)Distance(startPoint, goalPoint);
                return NavPath.CreateSuccess(NavPathStatus.Found, start, goal, gridVersion, startSnapped, goalSnapped, 0,
                    samePoints, sameCells, sameCost);
            }

            int width = grid.Width;
            int height = grid.Height;
            int total = width * height;
            double cellSize = grid.CellSize;
            double diagonalStep = Sqrt2 * cellSize;
            int startIndex = startY * width + startX;
            int goalIndex = goalY * width + goalX;

            var gScore = new double[total];
            Array.Fill(gScore, double.PositiveInfinity);
            var parent = new int[total];
            Array.Fill(parent, -1);
            var declared = new int[total];
            Array.Fill(declared, int.MaxValue);
            var heap = new OpenHeap(Math.Max(8, Math.Min(total, 1024)));

            gScore[startIndex] = 0.0;
            declared[startIndex] = 0;
            int declareCounter = 1;
            double startH = Heuristic(heuristicMode, startX, startY, goalX, goalY, cellSize);
            heap.Push(new OpenNode { F = heuristicWeight * startH, H = startH, G = 0.0, Order = 0, Cell = startIndex });

            long expanded = 0;
            bool found = false;
            bool budgetExceeded = false;
            int bestCell = -1;
            double bestH = double.PositiveInfinity;
            double bestG = double.PositiveInfinity;
            int bestOrder = int.MaxValue;

            while (heap.Count > 0)
            {
                if (budget > 0 && expanded >= budget)
                {
                    budgetExceeded = true;
                    break;
                }
                OpenNode node = heap.Pop();
                int cell = node.Cell;
                if (node.G > gScore[cell]) continue; // 过期堆项（该格已有更小 g）
                expanded++;
                int cx = cell % width;
                int cy = cell / width;
                if (cell == goalIndex)
                {
                    found = true;
                    break;
                }

                // 记录“已展开格中离目标启发值最小者”：先比 h，再比更小 g，再按声明（首次发现）顺序。
                double currentH = Heuristic(heuristicMode, cx, cy, goalX, goalY, cellSize);
                if (bestCell < 0
                    || currentH < bestH
                    || (currentH == bestH && (node.G < bestG || (node.G == bestG && declared[cell] < bestOrder))))
                {
                    bestCell = cell;
                    bestH = currentH;
                    bestG = node.G;
                    bestOrder = declared[cell];
                }

                for (int k = 0; k < 4; k++)
                {
                    int nx = cx + CardinalOffsets[k].Dx;
                    int ny = cy + CardinalOffsets[k].Dy;
                    if (!grid.IsWalkable(nx, ny)) continue;
                    double stepCost = cellSize * (1.0 + grid.GetExtraCost(nx, ny));
                    Relax(heap, parent, gScore, declared, ref declareCounter, cell, width, nx, ny, node.G + stepCost,
                        heuristicMode, goalX, goalY, cellSize, heuristicWeight);
                }
                if (allowDiagonal)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        int ox = DiagonalOffsets[k].Dx;
                        int oy = DiagonalOffsets[k].Dy;
                        int nx = cx + ox;
                        int ny = cy + oy;
                        if (!grid.IsWalkable(nx, ny)) continue;
                        if (preventCornerCutting && (!grid.IsWalkable(cx + ox, cy) || !grid.IsWalkable(cx, cy + oy))) continue;
                        double stepCost = diagonalStep * (1.0 + grid.GetExtraCost(nx, ny));
                        Relax(heap, parent, gScore, declared, ref declareCounter, cell, width, nx, ny, node.G + stepCost,
                            heuristicMode, goalX, goalY, cellSize, heuristicWeight);
                    }
                }
            }

            int expandedCount = (int)Math.Min(expanded, int.MaxValue);
            if (found)
            {
                List<(int X, int Y)> cells = ReconstructCells(parent, startIndex, goalIndex, width);
                List<Vector2> raw = BuildFoundPoints(grid, cells, startPoint, goalPoint);
                // 4 邻域（allowDiagonal=false）不做对角拉直：否则阶梯路径会被拉成对角直线，Cost 与 4 邻域步长语义矛盾。
                List<Vector2> points = smooth && allowDiagonal ? PathSmoother.Smooth(grid, raw, preventCornerCutting, maxSmoothIterations) : raw;
                float cost = (float)PolylineLength(points);
                return NavPath.CreateSuccess(NavPathStatus.Found, start, goal, gridVersion, startSnapped, goalSnapped,
                    expandedCount, points, cells, cost);
            }
            if (budgetExceeded)
            {
                return NavPath.CreateFailure(NavPathStatus.BudgetExceeded, start, goal, gridVersion, startSnapped, goalSnapped,
                    expandedCount, $"展开节点数达到上限 {budget}，搜索未完成。");
            }
            if (allowPartial && bestCell >= 0)
            {
                List<(int X, int Y)> cells = ReconstructCells(parent, startIndex, bestCell, width);
                List<Vector2> raw = BuildPartialPoints(grid, cells, startPoint);
                List<Vector2> points = smooth && allowDiagonal ? PathSmoother.Smooth(grid, raw, preventCornerCutting, maxSmoothIterations) : raw;
                float cost = (float)PolylineLength(points);
                return NavPath.CreateSuccess(NavPathStatus.Partial, start, goal, gridVersion, startSnapped, goalSnapped,
                    expandedCount, points, cells, cost);
            }
            return NavPath.CreateFailure(NavPathStatus.NoPath, start, goal, gridVersion, startSnapped, goalSnapped,
                expandedCount, "目标不可达（不存在可行路径）。");
        }

        /// <summary>
        /// 在格坐标下寻路。起点/终点取对应格的中心世界坐标后复用 <see cref="FindPath"/>；
        /// 因此越界/阻挡格的吸附、同格、预算、部分路径等行为与 <see cref="FindPath"/> 完全一致。
        /// </summary>
        /// <param name="grid">导航网格（null 返回 <see cref="NavPathStatus.InvalidGrid"/>）。</param>
        /// <param name="startX">起点格 X。</param>
        /// <param name="startY">起点格 Y。</param>
        /// <param name="goalX">终点格 X。</param>
        /// <param name="goalY">终点格 Y。</param>
        /// <param name="options">寻路选项；null 使用默认选项。</param>
        /// <returns>寻路结果（永不为 null）。</returns>
        public static NavPath FindPathCells(NavGrid grid, int startX, int startY, int goalX, int goalY, PathfindingOptions? options = null)
        {
            if (grid == null)
            {
                return NavPath.CreateFailure(NavPathStatus.InvalidGrid, default, default, 0, false, false, 0, "导航网格为空（null）。");
            }
            return FindPath(grid, grid.CellCenter(startX, startY), grid.CellCenter(goalX, goalY), options);
        }

        /// <summary>解析端点：格可走则取原始世界点；否则在半径内吸附到最近可走格并取该格中心。</summary>
        private static bool TryResolveEndpoint(NavGrid grid, Vector2 world, int radius, out int cellX, out int cellY, out Vector2 point, out bool snapped)
        {
            cellX = 0;
            cellY = 0;
            point = world;
            snapped = false;
            if (!grid.TryWorldToRawCell(world, out int rawX, out int rawY)) return false;
            if (grid.IsWalkable(rawX, rawY))
            {
                cellX = rawX;
                cellY = rawY;
                return true;
            }
            if (!grid.TryFindNearestWalkable(world, radius, out int nx, out int ny)) return false;
            cellX = nx;
            cellY = ny;
            snapped = true;
            point = grid.CellCenter(nx, ny);
            return true;
        }

        /// <summary>启发值（未乘权重）。Manhattan / Octile / Euclidean / Chebyshev / Zero。</summary>
        private static double Heuristic(HeuristicMode mode, int x, int y, int goalX, int goalY, double cellSize)
        {
            double dx = Math.Abs(goalX - x);
            double dy = Math.Abs(goalY - y);
            switch (mode)
            {
                case HeuristicMode.Manhattan:
                    return (dx + dy) * cellSize;
                case HeuristicMode.Octile:
                {
                    double min = Math.Min(dx, dy);
                    double max = Math.Max(dx, dy);
                    return (max + (Sqrt2 - 1.0) * min) * cellSize;
                }
                case HeuristicMode.Euclidean:
                    return Math.Sqrt(dx * dx + dy * dy) * cellSize;
                case HeuristicMode.Chebyshev:
                    return Math.Max(dx, dy) * cellSize;
                case HeuristicMode.Zero:
                default:
                    return 0.0;
            }
        }

        /// <summary>松弛一个邻居：newG 严格更小时更新父节点/代价值并压入开放堆（允许重新开放已展开格）。</summary>
        private static void Relax(OpenHeap heap, int[] parent, double[] gScore, int[] declared, ref int declareCounter,
            int cell, int width, int nx, int ny, double newG, HeuristicMode mode, int goalX, int goalY, double cellSize, double weight)
        {
            int index = ny * width + nx;
            if (newG >= gScore[index]) return;
            gScore[index] = newG;
            parent[index] = cell;
            if (declared[index] == int.MaxValue) declared[index] = declareCounter++;
            double h = Heuristic(mode, nx, ny, goalX, goalY, cellSize);
            heap.Push(new OpenNode { F = newG + weight * h, H = h, G = newG, Order = declared[index], Cell = index });
        }

        /// <summary>沿 parent 链重建格序列（起点 → 终点），并保证首格为起点格。</summary>
        private static List<(int X, int Y)> ReconstructCells(int[] parent, int startIndex, int endIndex, int width)
        {
            var cells = new List<(int X, int Y)>();
            int guard = parent.Length + 1;
            int current = endIndex;
            while (current >= 0 && guard-- > 0)
            {
                cells.Add((current % width, current / width));
                if (current == startIndex) break;
                current = parent[current];
            }
            cells.Reverse();
            (int X, int Y) startCell = (startIndex % width, startIndex / width);
            if (cells.Count == 0 || cells[0] != startCell) cells.Insert(0, startCell);
            return cells;
        }

        /// <summary>
        /// 由完整路径格序列生成原始折线：首点 = 起点世界点，末点 = 终点世界点，中间为格中心。
        /// 当起点/终点偏离格中心且首/末段会穿过阻挡格内部（仅可能在允许切角时发生）时，额外插入所属格中心以保证折线不穿墙。
        /// </summary>
        private static List<Vector2> BuildFoundPoints(NavGrid grid, List<(int X, int Y)> cells, Vector2 startPoint, Vector2 goalPoint)
        {
            int count = cells.Count;
            var raw = new List<Vector2>(count + 3);
            raw.Add(startPoint);
            if (count <= 1)
            {
                if (count == 1 && startPoint != goalPoint) raw.Add(goalPoint);
                return raw;
            }
            if (count == 2)
            {
                Vector2 c0 = grid.CellCenter(cells[0].X, cells[0].Y);
                Vector2 c1 = grid.CellCenter(cells[1].X, cells[1].Y);
                if (!PathSmoother.HasLineOfSight(grid, startPoint, goalPoint, false))
                {
                    raw.Add(c0);
                    raw.Add(c1);
                }
                raw.Add(goalPoint);
                return raw;
            }
            Vector2 firstCenter = grid.CellCenter(cells[0].X, cells[0].Y);
            Vector2 secondCenter = grid.CellCenter(cells[1].X, cells[1].Y);
            if (!PathSmoother.HasLineOfSight(grid, startPoint, secondCenter, false)) raw.Add(firstCenter);
            for (int i = 1; i <= count - 2; i++)
            {
                raw.Add(grid.CellCenter(cells[i].X, cells[i].Y));
            }
            Vector2 previousCenter = grid.CellCenter(cells[count - 2].X, cells[count - 2].Y);
            Vector2 goalCenter = grid.CellCenter(cells[count - 1].X, cells[count - 1].Y);
            if (!PathSmoother.HasLineOfSight(grid, previousCenter, goalPoint, false)) raw.Add(goalCenter);
            raw.Add(goalPoint);
            return raw;
        }

        /// <summary>
        /// 由部分路径格序列生成原始折线：首点 = 起点世界点，末点 = 最接近目标的可达格中心（即末格中心）。
        /// 末格 == 起点格且起点恰在格中心时只返回起点一个点（该点即末格中心）。
        /// </summary>
        private static List<Vector2> BuildPartialPoints(NavGrid grid, List<(int X, int Y)> cells, Vector2 startPoint)
        {
            int count = cells.Count;
            var raw = new List<Vector2>(count + 3);
            raw.Add(startPoint);
            if (count <= 0) return raw;
            Vector2 lastCenter = grid.CellCenter(cells[count - 1].X, cells[count - 1].Y);
            if (count == 1)
            {
                if (startPoint != lastCenter) raw.Add(lastCenter);
                return raw;
            }
            Vector2 firstCenter = grid.CellCenter(cells[0].X, cells[0].Y);
            Vector2 secondCenter = grid.CellCenter(cells[1].X, cells[1].Y);
            if (!PathSmoother.HasLineOfSight(grid, startPoint, secondCenter, false)) raw.Add(firstCenter);
            for (int i = 1; i <= count - 2; i++)
            {
                raw.Add(grid.CellCenter(cells[i].X, cells[i].Y));
            }
            raw.Add(lastCenter);
            return raw;
        }

        /// <summary>折线世界长度。</summary>
        private static double PolylineLength(IReadOnlyList<Vector2> points)
        {
            double length = 0.0;
            for (int i = 1; i < points.Count; i++)
            {
                length += Distance(points[i - 1], points[i]);
            }
            return length;
        }

        /// <summary>两点欧氏距离（double 精度）。</summary>
        private static double Distance(Vector2 a, Vector2 b)
        {
            double dx = (double)b.X - a.X;
            double dy = (double)b.Y - a.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>开放堆节点：F = G + weight * H；tie-break 依次为更小 F、更小 H、更小 G、更早声明顺序。</summary>
        private struct OpenNode
        {
            public double F;
            public double H;
            public double G;
            public int Order;
            public int Cell;
        }

        /// <summary>确定性二叉最小堆（数组实现，无 LINQ/无每节点对象分配）。</summary>
        private sealed class OpenHeap
        {
            private OpenNode[] _items;

            public OpenHeap(int capacity)
            {
                _items = new OpenNode[Math.Max(4, capacity)];
            }

            public int Count { get; private set; }

            public void Push(OpenNode node)
            {
                if (Count == _items.Length) Array.Resize(ref _items, _items.Length * 2);
                int index = Count++;
                _items[index] = node;
                while (index > 0)
                {
                    int parentIndex = (index - 1) >> 1;
                    if (!Less(in _items[index], in _items[parentIndex])) break;
                    OpenNode temp = _items[index];
                    _items[index] = _items[parentIndex];
                    _items[parentIndex] = temp;
                    index = parentIndex;
                }
            }

            public OpenNode Pop()
            {
                OpenNode root = _items[0];
                int last = --Count;
                if (last > 0)
                {
                    _items[0] = _items[last];
                    int index = 0;
                    while (true)
                    {
                        int left = index * 2 + 1;
                        if (left >= last) break;
                        int right = left + 1;
                        int smallest = right < last && Less(in _items[right], in _items[left]) ? right : left;
                        if (!Less(in _items[smallest], in _items[index])) break;
                        OpenNode temp = _items[index];
                        _items[index] = _items[smallest];
                        _items[smallest] = temp;
                        index = smallest;
                    }
                }
                return root;
            }

            private static bool Less(in OpenNode a, in OpenNode b)
            {
                if (a.F != b.F) return a.F < b.F;
                if (a.H != b.H) return a.H < b.H;
                if (a.G != b.G) return a.G < b.G;
                return a.Order < b.Order;
            }
        }
    }
}