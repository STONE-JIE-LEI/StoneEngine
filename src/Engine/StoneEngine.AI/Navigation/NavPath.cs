using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI.Navigation
{
    /// <summary>寻路结果状态。</summary>
    public enum NavPathStatus
    {
        /// <summary>找到从起点到终点的完整路径。</summary>
        Found,
        /// <summary>目标不可达，返回搜索中得到的最接近目标的可达部分路径。</summary>
        Partial,
        /// <summary>目标不可达，且未允许返回部分路径。</summary>
        NoPath,
        /// <summary>展开节点数超出 <see cref="PathfindingOptions.MaxExpandedNodes"/> 预算。</summary>
        BudgetExceeded,
        /// <summary>导航网格无效（例如为 null）。</summary>
        InvalidGrid,
        /// <summary>起点不可走（或越界），且在搜索半径内找不到可走格。</summary>
        InvalidStart,
        /// <summary>终点不可走（或越界），且在搜索半径内找不到可走格。</summary>
        InvalidGoal,
        /// <summary>请求已取消（不会执行寻路）。</summary>
        Cancelled
    }

    /// <summary>A* 启发函数类型。</summary>
    public enum HeuristicMode
    {
        /// <summary>曼哈顿距离（4 邻域可采纳；8 邻域时可能高估）。</summary>
        Manhattan,
        /// <summary>八方向距离（对角 √2；4/8 邻域均可采纳，默认）。</summary>
        Octile,
        /// <summary>欧氏距离（直线距离）。</summary>
        Euclidean,
        /// <summary>切比雪夫距离（8 邻域步数 × CellSize）。</summary>
        Chebyshev,
        /// <summary>零启发（等价 Dijkstra）。</summary>
        Zero
    }

    /// <summary>寻路选项；未显式覆盖的项沿用 <see cref="NavGrid"/> 自身配置。</summary>
    public sealed class PathfindingOptions
    {
        /// <summary>是否允许 8 邻域对角移动；null 表示使用网格的 <see cref="NavGrid.AllowDiagonal"/>。</summary>
        public bool? AllowDiagonal { get; set; }

        /// <summary>是否禁止对角切角；null 表示使用网格的 <see cref="NavGrid.PreventCornerCutting"/>。</summary>
        public bool? PreventCornerCutting { get; set; }

        /// <summary>启发函数类型（默认 <see cref="HeuristicMode.Octile"/>）。</summary>
        public HeuristicMode Heuristic { get; set; } = HeuristicMode.Octile;

        /// <summary>启发权重（≥1；大于 1 为加权 A*，牺牲最优性换取速度；小于 1 按 1 处理）。</summary>
        public float HeuristicWeight { get; set; } = 1f;

        /// <summary>最大展开节点数；0 表示不限；超出返回 <see cref="NavPathStatus.BudgetExceeded"/>。</summary>
        public int MaxExpandedNodes { get; set; }

        /// <summary>目标不可达时是否返回部分路径（<see cref="NavPathStatus.Partial"/>）。默认 true。</summary>
        public bool AllowPartialPath { get; set; } = true;

        /// <summary>起点/终点格不可走或越界时的最近可走格搜索半径（单位：格，方形窗口）；默认 8。</summary>
        public int NearestWalkableSearchRadius { get; set; } = 8;

        /// <summary>
        /// 是否对结果折线做视线平滑（拉直）。默认 true。
        /// <para>仅在有效 <c>AllowDiagonal=true</c> 时生效；4 邻域寻路（<c>AllowDiagonal=false</c>）不做对角拉直，
        /// 以保证 4 邻域结果代价等于网格步长之和、折线不出现对角捷径。</para>
        /// </summary>
        public bool SmoothPath { get; set; } = true;

        /// <summary>平滑最多执行的视线检测次数（安全上限）。默认 2048。</summary>
        public int MaxSmoothIterations { get; set; } = 2048;
    }

    /// <summary>
    /// 一次寻路请求的结果（不可变）。
    /// <para>失败（<see cref="Status"/> 不是 Found/Partial）时 <see cref="Points"/> 与 <see cref="Cells"/> 为空；
    /// 部分路径时 <see cref="Points"/> 至少包含起点，最后一点为最接近目标的可达格中心。</para>
    /// <para><see cref="Cost"/> 为最终折线（<see cref="Points"/>）的世界长度。</para>
    /// </summary>
    public sealed class NavPath
    {
        private static readonly Vector2[] EmptyPoints = Array.Empty<Vector2>();
        private static readonly (int X, int Y)[] EmptyCells = Array.Empty<(int X, int Y)>();

        private NavPath(NavPathStatus status, IReadOnlyList<Vector2> points, IReadOnlyList<(int X, int Y)> cells, float cost,
            int expandedNodes, int gridVersion, Vector2 requestedStart, Vector2 requestedGoal,
            bool startSnapped, bool goalSnapped, string? error)
        {
            Status = status;
            Points = points;
            Cells = cells;
            Cost = cost;
            ExpandedNodes = expandedNodes;
            GridVersion = gridVersion;
            RequestedStart = requestedStart;
            RequestedGoal = requestedGoal;
            StartSnapped = startSnapped;
            GoalSnapped = goalSnapped;
            Error = error;
        }

        /// <summary>折线路径点（世界坐标）。失败时为空；Found/Partial 时首点为起点、末点为终点（或部分路径终点）。</summary>
        public IReadOnlyList<Vector2> Points { get; }

        /// <summary>网格路径经过的格（起点格 → 终点格）；失败时为空；同格 Found 时仅含该格。</summary>
        public IReadOnlyList<(int X, int Y)> Cells { get; }

        /// <summary>结果状态。</summary>
        public NavPathStatus Status { get; }

        /// <summary>是否为部分路径（<see cref="Status"/> == <see cref="NavPathStatus.Partial"/>）。</summary>
        public bool IsPartial => Status == NavPathStatus.Partial;

        /// <summary>是否成功（Found 或 Partial）。</summary>
        public bool Success => Status == NavPathStatus.Found || Status == NavPathStatus.Partial;

        /// <summary>最终折线（<see cref="Points"/>）的世界长度；失败时为 0。</summary>
        public float Cost { get; }

        /// <summary>A* 展开（弹出并处理）的节点数；同格/失败校验时为 0。</summary>
        public int ExpandedNodes { get; }

        /// <summary>计算该路径时的网格 <see cref="NavGrid.Version"/>；网格无效时为 0。</summary>
        public int GridVersion { get; }

        /// <summary>请求的原始起点世界坐标。</summary>
        public Vector2 RequestedStart { get; }

        /// <summary>请求的原始终点世界坐标。</summary>
        public Vector2 RequestedGoal { get; }

        /// <summary>起点是否因所在格不可走/越界而被吸附到最近可走格（此时路径首点为该格中心）。</summary>
        public bool StartSnapped { get; }

        /// <summary>终点是否因所在格不可走/越界而被吸附到最近可走格（此时路径末点为该格中心）。</summary>
        public bool GoalSnapped { get; }

        /// <summary>失败/异常原因（Found/Partial 时为 null）。</summary>
        public string? Error { get; }

        /// <summary>创建失败结果（Points/Cells 为空、Cost 为 0）。内部工厂。</summary>
        internal static NavPath CreateFailure(NavPathStatus status, Vector2 requestedStart, Vector2 requestedGoal, int gridVersion,
            bool startSnapped, bool goalSnapped, int expandedNodes, string error)
        {
            return new NavPath(status, EmptyPoints, EmptyCells, 0f, expandedNodes, gridVersion, requestedStart, requestedGoal,
                startSnapped, goalSnapped, error);
        }

        /// <summary>创建成功结果（Found / Partial）。内部工厂。</summary>
        internal static NavPath CreateSuccess(NavPathStatus status, Vector2 requestedStart, Vector2 requestedGoal, int gridVersion,
            bool startSnapped, bool goalSnapped, int expandedNodes, IReadOnlyList<Vector2> points,
            IReadOnlyList<(int X, int Y)> cells, float cost)
        {
            return new NavPath(status, points, cells, cost, expandedNodes, gridVersion, requestedStart, requestedGoal,
                startSnapped, goalSnapped, null);
        }
    }
}