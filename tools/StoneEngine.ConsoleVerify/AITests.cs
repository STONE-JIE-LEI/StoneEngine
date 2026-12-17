using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.AI;
using StoneEngine.AI.BehaviorTree;
using StoneEngine.AI.Components;
using StoneEngine.AI.Navigation;
using StoneEngine.AI.Perception;
using StoneEngine.AI.Steering;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.SceneAssets;

/// <summary>
/// 引擎侧 AI 模块独立验收套件（T6）。
/// <para>
/// 由 <c>Program.cs</c> 在 <c>ASSETREG_ALL_PASS</c> 之后调用 <see cref="Run"/>；断言通过传入的 check 回调输出 PASS/FAIL。
/// 本文件只依赖公开契约（计划 §2.2/§2.3/§2.4/§2.6），不引用实现内部细节；覆盖：
/// NavGrid 基础/坐标/版本/Resize/最近可走格、A*（4/8 邻域、绕障、切角正反、额外代价、权重、预算、部分路径、吸附、同格、越界、确定性）、
/// 路径平滑与视线、.ainav IO、PathfindingService、Steering 纯函数、ChaseAgent（直接/寻路/重规划/切换/NoPath/Partial/卡住/确定性/Reset）、
/// PerceptionMath 与 AIPerceptionComponent、Blackboard + 条件运算符 + FSM 实例语义 + .aifsm IO、BehaviorTree、
/// 三个 AI 组件的无参构造/[SceneProperty] 元数据/SceneComponentRegistry 扫描、AISystem/AISystemInitializer 接线、
/// SceneAIBinder 端到端绑定（含损坏资产/缺失资产宽容降级与空资产解绑）。
/// </para>
/// </summary>
internal static class AITests
{
    private const float Tol = 1e-3f;
    private const float Dt = 1f / 60f;

    private static Action<bool, string, string> _check = null!;
    private static void Check(bool cond, string label, string detail = "") => _check(cond, label, detail);

    /// <summary>运行全部 AI 引擎断言；由 Program.cs 传入其 Check 本地函数。</summary>
    public static void Run(Action<bool, string, string> check)
    {
        _check = check ?? throw new ArgumentNullException(nameof(check));
        SectionNavGrid();
        SectionAStar();
        SectionSmoothing();
        SectionNavIo();
        SectionPathfindingService();
        SectionSteering();
        SectionChaseAgent();
        SectionPerception();
        SectionBlackboardAndConditions();
        SectionStateMachine();
        SectionFsmIo();
        SectionFsmLayout();
        SectionBehaviorTree();
        SectionComponentsAndRegistry();
        SectionAISystemWiring();
        SectionSceneBinding();
    }

    // ======================================================================
    //  公共测试助手
    // ======================================================================

    private static bool Near(float a, float b, float tol = Tol) => MathF.Abs(a - b) <= tol;

    private static bool NearV(Vector2 a, Vector2 b, float tol = Tol) => MathF.Abs(a.X - b.X) <= tol && MathF.Abs(a.Y - b.Y) <= tol;

    private static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

    private static string Fmt(Vector2 v) => $"({v.X:0.###},{v.Y:0.###})";

    private static float PolylineLength(IReadOnlyList<Vector2> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++) length += Vector2.Distance(points[i - 1], points[i]);
        return length;
    }

    private static NavGrid MakeGrid(int width, int height, float cellSize = 32f, Vector2 origin = default)
        => new NavGrid(width, height, cellSize, origin);

    private static GameTime Frame(float dt) => new GameTime(TimeSpan.FromSeconds(dt), TimeSpan.FromSeconds(dt));

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); return false; }
        catch (T) { return true; }
        catch { return false; }
    }

    /// <summary>沿折线按小步长采样，检查所有采样点都在可走格内（用于验证平滑路径不穿墙/不切角）。</summary>
    private static bool SamplesWalkable(NavGrid grid, IReadOnlyList<Vector2> points)
    {
        if (points.Count == 0) return true;
        if (!grid.IsWalkableWorld(points[0])) return false;
        float step = MathF.Max(1f, grid.CellSize / 8f);
        for (int i = 1; i < points.Count; i++)
        {
            Vector2 a = points[i - 1];
            Vector2 b = points[i];
            float length = Vector2.Distance(a, b);
            int samples = Math.Max(1, (int)MathF.Ceiling(length / step));
            for (int s = 1; s <= samples; s++)
            {
                Vector2 p = Vector2.Lerp(a, b, s / (float)samples);
                if (!grid.IsWalkableWorld(p)) return false;
            }
        }
        return true;
    }

    private static bool CellsWalkable(NavGrid grid, NavPath path)
    {
        for (int i = 0; i < path.Cells.Count; i++)
        {
            var c = path.Cells[i];
            if (!grid.IsWalkable(c.X, c.Y)) return false;
        }
        return true;
    }

    private static bool CellsAdjacent(IReadOnlyList<(int X, int Y)> cells)
    {
        for (int i = 1; i < cells.Count; i++)
        {
            int dx = Math.Abs(cells[i].X - cells[i - 1].X);
            int dy = Math.Abs(cells[i].Y - cells[i - 1].Y);
            if (dx > 1 || dy > 1 || (dx == 0 && dy == 0)) return false;
        }
        return true;
    }

    private static string Describe(NavPath p)
        => $"status={p.Status} pts={p.Points.Count} cells={p.Cells.Count} cost={p.Cost:0.###} exp={p.ExpandedNodes}";

    // ======================================================================
    //  1. NavGrid 基础：构造/坐标/边界/Version/额外代价/Resize/Clone/最近可走格
    // ======================================================================
    private static void SectionNavGrid()
    {
        Console.WriteLine("--- ai: navgrid ---");

        // 构造默认值
        var g = MakeGrid(10, 6);
        Check(g.Width == 10 && g.Height == 6 && Near(g.CellSize, 32f) && g.Origin == Vector2.Zero
              && g.AllowDiagonal && g.PreventCornerCutting && g.Version == 1
              && g.WalkableCount == 60 && g.BlockedCount == 0,
            "NAV 构造默认值（10x6 / cellSize=32 / origin=0 / 对角开 / 防切角开 / Version=1 / 全可走）",
            $"w={g.Width} h={g.Height} cs={g.CellSize} ver={g.Version} walk={g.WalkableCount}");

        // 坐标换算（含原点偏移）
        var gc = new NavGrid(4, 3, 16f, new Vector2(100f, -50f));
        Check(NearV(gc.CellToWorld(2, 3), new Vector2(132f, -2f)) && NearV(gc.CellCenter(2, 3), new Vector2(140f, 6f)),
            "NAV CellToWorld=Origin+x*CellSize（左上角）；CellCenter=左上角+半格",
            $"world={Fmt(gc.CellToWorld(2, 3))} center={Fmt(gc.CellCenter(2, 3))}");
        bool tcOrigin = gc.TryWorldToCell(new Vector2(100f, -50f), out int tx0, out int ty0) && tx0 == 0 && ty0 == 0;
        bool tcCenter = gc.TryWorldToCell(new Vector2(140f, -10f), out int tx1, out int ty1) && tx1 == 2 && ty1 == 2;
        bool tcOob = !gc.TryWorldToCell(new Vector2(99.9f, -50f), out _, out _)
                     && !gc.TryWorldToCell(new Vector2(100f + 4 * 16f, -50f), out _, out _)
                     && !gc.TryWorldToCell(new Vector2(100f + 3 * 16f, -50f + 3 * 16f), out _, out _);
        bool tcOk = tcOrigin && tcCenter && tcOob;
        Check(tcOk, "NAV TryWorldToCell：floor 取整 / 左上角边界 / 越界返回 false",
            $"origin->({tx0},{ty0}) center->({tx1},{ty1}) oob={tcOob}");
        Vector2 rawCell = gc.WorldToCell(new Vector2(100f - 1f, -50f - 1f));
        Check(NearV(rawCell, new Vector2(-1f, -1f)) && !gc.IsWalkableWorld(new Vector2(100f - 1f, -50f - 1f))
              && gc.IsWalkableWorld(gc.CellCenter(0, 0)) && !float.IsFinite(gc.WorldToCell(new Vector2(float.NaN, 0f)).X),
            "NAV WorldToCell 可返回越界格；IsWalkableWorld 越界/NaN=false",
            $"raw={Fmt(rawCell)}");

        // InBounds / IsWalkable
        Check(g.InBounds(0, 0) && g.InBounds(9, 5) && !g.InBounds(10, 0) && !g.InBounds(0, 6) && !g.InBounds(-1, 0)
              && !g.IsWalkable(-1, 0) && !g.IsWalkable(10, 5) && g.IsWalkable(9, 5),
            "NAV InBounds/IsWalkable 边界（含负坐标）", "-");

        // SetBlocked/SetWalkable 计数与 Version
        int v0 = g.Version;
        g.SetBlocked(2, 2, true);
        bool blockOk = !g.IsWalkable(2, 2) && g.WalkableCount == 59 && g.BlockedCount == 1 && g.Version == v0 + 1;
        g.SetBlocked(2, 2, true); // 幂等：不变化不自增
        bool blockIdem = g.Version == v0 + 1 && g.BlockedCount == 1;
        g.SetWalkable(2, 2, true);
        bool unblockOk = g.IsWalkable(2, 2) && g.WalkableCount == 60 && g.BlockedCount == 0 && g.Version == v0 + 2;
        g.SetBlocked(-1, 0, true); // 越界忽略
        g.SetBlocked(10, 5, true);
        bool oobIgnore = g.Version == v0 + 2 && g.WalkableCount == 60;
        Check(blockOk && blockIdem && unblockOk && oobIgnore,
            "NAV SetBlocked/SetWalkable：计数同步、状态真变化才 Version++、越界忽略",
            $"v={v0}->{g.Version} walk={g.WalkableCount}");

        int vAll = g.Version;
        g.SetAllWalkable(false);
        bool allBlocked = g.WalkableCount == 0 && g.BlockedCount == 60 && g.Version == vAll + 1 && !g.IsWalkable(5, 5);
        g.SetAllWalkable(false);
        bool allIdem = g.Version == vAll + 1;
        g.SetAllWalkable(true);
        bool allRestored = g.WalkableCount == 60 && g.Version == vAll + 2;
        Check(allBlocked && allIdem && allRestored, "NAV SetAllWalkable：全阻挡/全可走 + Version 仅真变化自增",
            $"v={vAll}->{g.Version}");

        // 额外代价
        int vCost = g.Version;
        g.SetExtraCost(1, 1, 2.5f);
        bool costOk = Near(g.GetExtraCost(1, 1), 2.5f) && g.Version == vCost + 1 && Near(g.GetExtraCost(9, 5), 0f) && Near(g.GetExtraCost(-1, 0), 0f);
        g.SetExtraCost(1, 1, 2.5f);
        bool costIdem = g.Version == vCost + 1;
        g.SetExtraCost(1, 1, -3f); // 负值按 0
        bool costNeg = Near(g.GetExtraCost(1, 1), 0f) && g.Version == vCost + 2;
        Check(costOk && costIdem && costNeg, "NAV SetExtraCost/GetExtraCost：读写、负值按 0、Version 语义",
            $"cost={g.GetExtraCost(1, 1)} v={g.Version}");

        // 配置改动自增 Version
        int vCfg = g.Version;
        g.AllowDiagonal = false;
        bool cfgA = !g.AllowDiagonal && g.Version == vCfg + 1;
        g.AllowDiagonal = false;
        bool cfgA2 = g.Version == vCfg + 1;
        g.PreventCornerCutting = false;
        bool cfgB = !g.PreventCornerCutting && g.Version == vCfg + 2;
        g.CellSize = 64f;
        bool cfgC = Near(g.CellSize, 64f) && g.Version == vCfg + 3;
        g.Origin = new Vector2(5f, 5f);
        bool cfgD = g.Origin == new Vector2(5f, 5f) && g.Version == vCfg + 4;
        g.CellSize = 64f;
        g.Origin = new Vector2(5f, 5f);
        bool cfgIdem = g.Version == vCfg + 4;
        Check(cfgA && cfgA2 && cfgB && cfgC && cfgD && cfgIdem,
            "NAV 配置改动（AllowDiagonal/PreventCornerCutting/CellSize/Origin）自增 Version；同值不增",
            $"v={vCfg}->{g.Version}");

        // 构造参数校验
        Check(Throws<ArgumentOutOfRangeException>(() => new NavGrid(0, 3))
              && Throws<ArgumentOutOfRangeException>(() => new NavGrid(3, 0))
              && Throws<ArgumentOutOfRangeException>(() => new NavGrid(3, 3, 0f))
              && Throws<ArgumentOutOfRangeException>(() => new NavGrid(3, 3, -8f))
              && Throws<ArgumentOutOfRangeException>(() => new NavGrid(3, 3, 32f, new Vector2(float.NaN, 0f))),
            "NAV 构造校验：宽/高<=0、CellSize<=0、Origin 非有限 ⇒ ArgumentOutOfRangeException", "-");

        // 最近可走格：tie-break（y 小优先、x 小优先）与欧氏距离
        var near = MakeGrid(5, 5);
        near.SetBlocked(2, 2, true);
        bool n1 = near.TryFindNearestWalkable(near.CellCenter(2, 2), 1, out int nx1, out int ny1);
        Check(n1 && nx1 == 2 && ny1 == 1,
            "NAV TryFindNearestWalkable：等距候选按 y 小优先（(2,2) 被挡 ⇒ 命中 (2,1)）", $"({nx1},{ny1})");

        near.SetBlocked(2, 1, true);
        near.SetBlocked(1, 2, true);
        near.SetBlocked(3, 2, true);
        bool n2 = near.TryFindNearestWalkable(near.CellCenter(2, 2), 2, out int nx2, out int ny2);
        Check(n2 && nx2 == 2 && ny2 == 3,
            "NAV TryFindNearestWalkable：唯一正交邻格可达时命中 (2,3)（对角更远不选）", $"({nx2},{ny2})");

        var nearOff = MakeGrid(5, 5);
        nearOff.SetBlocked(2, 2, true);
        Vector2 offWorld = nearOff.CellCenter(2, 2) + new Vector2(0f, 10f);
        bool n3 = nearOff.TryFindNearestWalkable(offWorld, 2, out int nx3, out int ny3);
        Check(n3 && nx3 == 2 && ny3 == 3,
            "NAV TryFindNearestWalkable：按 world 到格中心欧氏距离由近到远（偏下 10px ⇒ (2,3)）", $"({nx3},{ny3})");

        bool n4 = nearOff.TryFindNearestWalkable(nearOff.CellCenter(0, 0) + new Vector2(-100f, 0f), 8, out int nx4, out int ny4);
        Check(n4 && nx4 == 0 && ny4 == 0,
            "NAV TryFindNearestWalkable：world 在网格外仍可在半径窗口内找到最近可走格", $"({nx4},{ny4})");

        var farBlocked = MakeGrid(5, 5);
        farBlocked.SetAllWalkable(false);
        farBlocked.SetWalkable(4, 2, true);
        bool n5 = farBlocked.TryFindNearestWalkable(farBlocked.CellCenter(2, 2), 1, out _, out _);
        bool n6 = farBlocked.TryFindNearestWalkable(farBlocked.CellCenter(2, 2), 2, out int nx6, out int ny6);
        bool n7 = farBlocked.TryFindNearestWalkable(farBlocked.CellCenter(2, 2), -1, out _, out _);
        Check(!n5 && n6 && nx6 == 4 && ny6 == 2 && !n7,
            "NAV TryFindNearestWalkable：半径不足 false / 半径足够命中 2 格外的 (4,2) / 负半径 false",
            $"r1={n5} r2=({nx6},{ny6}) neg={n7}");

        var radiusZero = MakeGrid(3, 3);
        radiusZero.SetBlocked(1, 1, true);
        bool z1 = radiusZero.TryFindNearestWalkable(radiusZero.CellCenter(1, 1), 0, out _, out _);
        bool z2 = radiusZero.TryFindNearestWalkable(radiusZero.CellCenter(0, 0), 0, out int zx, out int zy);
        Check(!z1 && z2 && zx == 0 && zy == 0,
            "NAV TryFindNearestWalkable：maxRadius=0 只检查所在格（可走命中/阻挡失败）", $"blocked={z1} walk=({zx},{zy})");

        // Resize：保留重叠、新格可走、额外代价保留、Version++
        var rs = new NavGrid(4, 3, 32f);
        rs.SetBlocked(1, 1, true);
        rs.SetExtraCost(2, 2, 3f);
        int vResize = rs.Version;
        rs.Resize(6, 5);
        bool growOk = rs.Width == 6 && rs.Height == 5 && rs.Version == vResize + 1
                      && !rs.IsWalkable(1, 1) && rs.IsWalkable(0, 0) && rs.IsWalkable(5, 4) && rs.IsWalkable(4, 1)
                      && Near(rs.GetExtraCost(2, 2), 3f) && Near(rs.GetExtraCost(5, 4), 0f)
                      && rs.WalkableCount == 29 && rs.BlockedCount == 1;
        rs.Resize(2, 2);
        bool shrinkOk = rs.Width == 2 && rs.Height == 2 && !rs.IsWalkable(1, 1) && rs.IsWalkable(0, 0)
                        && rs.WalkableCount == 3 && rs.BlockedCount == 1 && rs.Version == vResize + 2;
        rs.Resize(2, 2);
        bool sameSizeOk = rs.Version == vResize + 3;
        Check(growOk && shrinkOk && sameSizeOk,
            "NAV Resize：扩大/缩小保留重叠（可走+额外代价）、新格可走、Version 每次自增",
            $"grow={growOk} shrink={shrinkOk} same={sameSizeOk} v={rs.Version}");

        // Clone：深拷贝独立
        var src = new NavGrid(5, 4, 24f, new Vector2(7f, 9f));
        src.SetBlocked(3, 2, true);
        src.SetExtraCost(1, 1, 4f);
        src.AllowDiagonal = false;
        src.PreventCornerCutting = false;
        var clone = src.Clone();
        bool cloneSame = clone.Width == 5 && clone.Height == 4 && Near(clone.CellSize, 24f) && clone.Origin == new Vector2(7f, 9f)
                         && !clone.AllowDiagonal && !clone.PreventCornerCutting && !clone.IsWalkable(3, 2)
                         && Near(clone.GetExtraCost(1, 1), 4f) && clone.Version == src.Version;
        clone.SetBlocked(0, 0, true);
        clone.SetExtraCost(1, 1, 9f);
        clone.AllowDiagonal = true;
        bool cloneIndependent = src.IsWalkable(0, 0) && Near(src.GetExtraCost(1, 1), 4f) && !src.AllowDiagonal
                                && clone.IsWalkable(0, 0) == false && clone.AllowDiagonal;
        Check(cloneSame && cloneIndependent, "NAV Clone：深拷贝（格/代价/配置/Version 一致且互不影响）",
            $"same={cloneSame} independent={cloneIndependent}");

        // HasLineOfSight 委托
        var losGrid = MakeGrid(5, 1);
        losGrid.SetBlocked(2, 0, true);
        Check(losGrid.HasLineOfSight(losGrid.CellCenter(0, 0), losGrid.CellCenter(4, 0)) == false
              && MakeGrid(5, 1).HasLineOfSight(new Vector2(16f, 16f), new Vector2(144f, 16f)),
            "NAV HasLineOfSight 委托 PathSmoother（阻挡 false / 畅通 true）", "-");
    }

    // ======================================================================
    //  2. A*：直线、4/8 邻域、绕障、切角正反、额外代价、权重/启发、预算、Partial/NoPath、吸附、同格、越界、确定性
    // ======================================================================
    private static void SectionAStar()
    {
        Console.WriteLine("--- ai: astar ---");

        // 2.1 直线（默认平滑）
        var line = MakeGrid(10, 5);
        Vector2 ls = line.CellCenter(0, 2);
        Vector2 lg = line.CellCenter(9, 2);
        var lp = AStarPathfinder.FindPath(line, ls, lg);
        bool lineOk = lp.Status == NavPathStatus.Found && lp.Success && !lp.IsPartial && lp.Error == null
                      && lp.Points.Count == 2 && NearV(lp.Points[0], ls) && NearV(lp.Points[lp.Points.Count - 1], lg)
                      && Near(lp.Cost, 9f * 32f) && Near(lp.Cost, PolylineLength(lp.Points))
                      && lp.Cells.Count == 10 && lp.Cells[0] == (0, 2) && lp.Cells[9] == (9, 2)
                      && CellsAdjacent(lp.Cells) && CellsWalkable(line, lp)
                      && lp.ExpandedNodes >= 1 && lp.GridVersion == line.Version
                      && lp.RequestedStart == ls && lp.RequestedGoal == lg && !lp.StartSnapped && !lp.GoalSnapped;
        Check(lineOk, "A* 直线：Found / 平滑后 2 点 / Cost=折线长=9*32 / Cells 10 格 / 端点保持 / GridVersion",
            Describe(lp));

        // 平滑关闭：格中心序列
        var raw = AStarPathfinder.FindPath(line, ls, lg, new PathfindingOptions { SmoothPath = false });
        bool rawOk = raw.Points.Count == raw.Cells.Count && raw.Points.Count == 10
                     && NearV(raw.Points[0], ls) && NearV(raw.Points[9], lg)
                     && raw.Cells.Zip(raw.Points, (c, p) => NearV(p, line.CellCenter(c.X, c.Y))).All(x => x);
        Check(rawOk, "A* SmoothPath=false：Points=格中心序列（与 Cells 一一对应，首尾=请求点）",
            $"pts={raw.Points.Count} cells={raw.Cells.Count}");

        // 2.2 4 邻域 vs 8 邻域（5x5 对角）
        var diagGrid = MakeGrid(5, 5);
        var four = AStarPathfinder.FindPath(diagGrid, diagGrid.CellCenter(0, 0), diagGrid.CellCenter(4, 4),
            new PathfindingOptions { AllowDiagonal = false, SmoothPath = false });
        var eight = AStarPathfinder.FindPath(diagGrid, diagGrid.CellCenter(0, 0), diagGrid.CellCenter(4, 4),
            new PathfindingOptions { AllowDiagonal = true, SmoothPath = false });
        bool fourOk = four.Status == NavPathStatus.Found && four.Cells.Count == 9
                      && Near(four.Cost, 8f * 32f)
                      && four.Cells.All(c => c.X == 0 || c.Y == 0 || true);
        bool eightOk = eight.Status == NavPathStatus.Found && eight.Cells.Count == 5
                       && Near(eight.Cost, 4f * MathF.Sqrt(2f) * 32f);
        Check(fourOk && eightOk,
            "A* 4/8 邻域差异：无对角 9 格/代价 8*32；对角 5 格/代价 4*sqrt2*32",
            $"4邻域 cells={four.Cells.Count} cost={four.Cost:0.###}；8邻域 cells={eight.Cells.Count} cost={eight.Cost:0.###}");

        // 网格关闭对角时 options 可覆盖为开，反之亦然
        var noDiagGrid = MakeGrid(5, 5);
        noDiagGrid.AllowDiagonal = false;
        var overrideDiag = AStarPathfinder.FindPath(noDiagGrid, noDiagGrid.CellCenter(0, 0), noDiagGrid.CellCenter(4, 4),
            new PathfindingOptions { AllowDiagonal = true, SmoothPath = false });
        var overrideNoDiag = AStarPathfinder.FindPath(diagGrid, diagGrid.CellCenter(0, 0), diagGrid.CellCenter(4, 4),
            new PathfindingOptions { AllowDiagonal = false, SmoothPath = false });
        Check(overrideDiag.Cells.Count == 5 && overrideNoDiag.Cells.Count == 9,
            "A* options.AllowDiagonal 覆盖网格设置（null 才沿用网格）",
            $"grid-off+opt-on={overrideDiag.Cells.Count} grid-on+opt-off={overrideNoDiag.Cells.Count}");

        // 2.2b 回归（Lead/engine-nav）：4 邻域 + 默认平滑不得把阶梯路径拉成对角捷径
        var fourOpen = MakeGrid(4, 4);
        var fourSmooth = AStarPathfinder.FindPath(fourOpen, fourOpen.CellCenter(0, 0), fourOpen.CellCenter(3, 3),
            new PathfindingOptions { AllowDiagonal = false });
        float fourL1 = 0f;
        for (int i = 1; i < fourSmooth.Points.Count; i++)
            fourL1 += MathF.Abs(fourSmooth.Points[i].X - fourSmooth.Points[i - 1].X) + MathF.Abs(fourSmooth.Points[i].Y - fourSmooth.Points[i - 1].Y);
        bool fourNoDiagSteps = true;
        for (int i = 1; i < fourSmooth.Cells.Count; i++)
        {
            int dx = Math.Abs(fourSmooth.Cells[i].X - fourSmooth.Cells[i - 1].X);
            int dy = Math.Abs(fourSmooth.Cells[i].Y - fourSmooth.Cells[i - 1].Y);
            if (dx + dy != 1) { fourNoDiagSteps = false; break; }
        }
        var eightDefault = AStarPathfinder.FindPath(fourOpen, fourOpen.CellCenter(0, 0), fourOpen.CellCenter(3, 3));
        var gridNoDiag = MakeGrid(4, 4);
        gridNoDiag.AllowDiagonal = false;
        var gridNoDiagPath = AStarPathfinder.FindPath(gridNoDiag, gridNoDiag.CellCenter(0, 0), gridNoDiag.CellCenter(3, 3));
        bool fourSmoothOk = fourSmooth.Status == NavPathStatus.Found && Near(fourSmooth.Cost, 6f * 32f)
                            && fourSmooth.Cells.Count == 7 && fourSmooth.Points.Count == 7
                            && Near(fourL1, 6f * 32f) && fourNoDiagSteps;
        bool eightDefaultOk = eightDefault.Status == NavPathStatus.Found && Near(eightDefault.Cost, 3f * MathF.Sqrt(2f) * 32f, 0.01f)
                              && eightDefault.Points.Count == 2 && eightDefault.Cells.Count == 4;
        bool gridNoDiagOk = gridNoDiagPath.Status == NavPathStatus.Found && Near(gridNoDiagPath.Cost, 6f * 32f)
                            && gridNoDiagPath.Cells.Count == 7 && gridNoDiagPath.Points.Count == 7;
        Check(fourSmoothOk && eightDefaultOk && gridNoDiagOk,
            "A* 4 邻域+默认平滑回归：4x4 (0,0)→(3,3) 4 邻域 Cost=6*32=192（非 135.76）、Cells/Points=7、无对角步；8 邻域默认 Cost≈135.7645、Points=2、Cells=4；网格关闭对角同理",
            $"4邻域 cost={fourSmooth.Cost:0.###} pts={fourSmooth.Points.Count} cells={fourSmooth.Cells.Count} L1={fourL1:0.###}；8邻域 cost={eightDefault.Cost:0.###} pts={eightDefault.Points.Count} cells={eightDefault.Cells.Count}；grid-off cost={gridNoDiagPath.Cost:0.###}");

        // 2.3 障碍绕行：竖墙留缺口
        var maze = MakeGrid(9, 7);
        for (int y = 0; y < 5; y++) maze.SetBlocked(4, y, true); // 墙 x=4, y=0..4，缺口 y=5,6
        var mazePath = AStarPathfinder.FindPath(maze, maze.CellCenter(1, 1), maze.CellCenter(7, 1));
        bool mazeOk = mazePath.Status == NavPathStatus.Found && mazePath.Success
                      && mazePath.Cells.All(c => !(c.X == 4 && c.Y <= 4))
                      && mazePath.Cells.Any(c => c.Y >= 5)
                      && CellsWalkable(maze, mazePath) && CellsAdjacent(mazePath.Cells)
                      && SamplesWalkable(maze, mazePath.Points)
                      && mazePath.Cost > Vector2.Distance(maze.CellCenter(1, 1), maze.CellCenter(7, 1))
                      && Near(mazePath.Cost, PolylineLength(mazePath.Points));
        Check(mazeOk, "A* 障碍绕行：竖直墙（缺口下方）⇒ 路径经缺口、不穿阻挡、代价 > 直线",
            $"cost={mazePath.Cost:0.###} cells={mazePath.Cells.Count} maxY={mazePath.Cells.Max(c => c.Y)}");

        // 2.4 对角不切角（正/反两个方向）
        var cutA = MakeGrid(2, 2);
        cutA.SetBlocked(2, 0, true); // 越界忽略
        cutA.SetBlocked(1, 0, true);
        cutA.SetBlocked(0, 1, true);
        var cutAOn = AStarPathfinder.FindPath(cutA, cutA.CellCenter(0, 0), cutA.CellCenter(1, 1),
            new PathfindingOptions { AllowPartialPath = false, SmoothPath = false });
        var cutAOff = AStarPathfinder.FindPath(cutA, cutA.CellCenter(0, 0), cutA.CellCenter(1, 1),
            new PathfindingOptions { AllowPartialPath = false, PreventCornerCutting = false, SmoothPath = false });
        Check(cutAOn.Status == NavPathStatus.NoPath && cutAOn.Points.Count == 0 && cutAOn.Cells.Count == 0
              && !cutAOn.Success
              && cutAOff.Status == NavPathStatus.Found && cutAOff.Cells.Count == 2
              && Near(cutAOff.Cost, MathF.Sqrt(2f) * 32f),
            "A* 对角切角-正向（(0,0)→(1,1)，(1,0)/(0,1) 阻挡）：防切角⇒NoPath；允许切角⇒对角 Found cost=sqrt2*32",
            $"on={cutAOn.Status} off={cutAOff.Status} cost={cutAOff.Cost:0.###}");

        var cutB = MakeGrid(2, 2);
        cutB.SetBlocked(0, 0, true);
        cutB.SetBlocked(1, 1, true);
        var cutBOn = AStarPathfinder.FindPath(cutB, cutB.CellCenter(1, 0), cutB.CellCenter(0, 1),
            new PathfindingOptions { AllowPartialPath = false, SmoothPath = false });
        var cutBOff = AStarPathfinder.FindPath(cutB, cutB.CellCenter(1, 0), cutB.CellCenter(0, 1),
            new PathfindingOptions { AllowPartialPath = false, PreventCornerCutting = false, SmoothPath = false });
        Check(cutBOn.Status == NavPathStatus.NoPath
              && cutBOff.Status == NavPathStatus.Found && cutBOff.Cells.Count == 2 && Near(cutBOff.Cost, MathF.Sqrt(2f) * 32f),
            "A* 对角切角-反向（(1,0)→(0,1)，(0,0)/(1,1) 阻挡）：防切角⇒NoPath；允许⇒Found",
            $"on={cutBOn.Status} off={cutBOff.Status}");

        // 有绕路时防切角会绕行而不是切角：3x3 只挡 (1,0)，(0,0)→(1,1) 须经 (0,1) 绕行
        var cutDetour = MakeGrid(3, 3);
        cutDetour.SetBlocked(1, 0, true);
        var detourPath = AStarPathfinder.FindPath(cutDetour, cutDetour.CellCenter(0, 0), cutDetour.CellCenter(1, 1),
            new PathfindingOptions { SmoothPath = false });
        bool detourOk = detourPath.Status == NavPathStatus.Found && detourPath.Cells.Count == 3
                        && detourPath.Cells[0] == (0, 0) && detourPath.Cells[1] == (0, 1) && detourPath.Cells[2] == (1, 1)
                        && detourPath.Cells.All(c => !(c.X == 1 && c.Y == 0))
                        && Near(detourPath.Cost, 2f * 32f)
                        && SamplesWalkable(cutDetour, detourPath.Points);
        Check(detourOk, "A* 防切角有绕路：3x3 挡 (1,0) ⇒ (0,0)→(0,1)→(1,1) 绕行（Cells=3、不含阻挡、Cost=2*32），不切角",
            $"cells={detourPath.Cells.Count} cost={detourPath.Cost:0.###}");

        // 2.5 地形额外代价（只影响 A* 选路；NavPath.Cost 始终=最终 Points 折线几何世界长度，不含 extra）
        // a) 直走进入重格代价 = CellSize*(1+E) 的阈值：5x3、extra(2,1)=E；E=0.8 直穿 / E=0.9 绕行
        var heavyThreshold = MakeGrid(5, 3);
        heavyThreshold.SetExtraCost(2, 1, 0.8f);
        var straightCheap = AStarPathfinder.FindPath(heavyThreshold, heavyThreshold.CellCenter(0, 1), heavyThreshold.CellCenter(4, 1),
            new PathfindingOptions { SmoothPath = false });
        heavyThreshold.SetExtraCost(2, 1, 0.9f);
        var straightExpensive = AStarPathfinder.FindPath(heavyThreshold, heavyThreshold.CellCenter(0, 1), heavyThreshold.CellCenter(4, 1),
            new PathfindingOptions { SmoothPath = false });
        bool heavyThresholdOk = straightCheap.Status == NavPathStatus.Found && straightCheap.Cells.Any(c => c == (2, 1))
                                && Near(straightCheap.Cost, 4f * 32f)
                                && straightExpensive.Status == NavPathStatus.Found && straightExpensive.Cells.All(c => !(c == (2, 1)))
                                && Near(straightExpensive.Cost, (2f + 2f * MathF.Sqrt(2f)) * 32f)
                                && Near(straightExpensive.Cost, PolylineLength(straightExpensive.Points));
        Check(heavyThresholdOk, "A* 地形额外代价阈值（直走进入重格 g=CellSize*(1+E)）：5x3 (2,1) extra=0.8 ⇒ 直穿 Cost=4*32；extra=0.9 ⇒ 绕行 Cost≈4.828*32；Cost 不含 extra",
            $"E0.8 cells={straightCheap.Cells.Count} cost={straightCheap.Cost:0.###}; E0.9 cells={straightExpensive.Cells.Count} cost={straightExpensive.Cost:0.###}");

        // b) 对角进入重格代价缩放：2x2、extra(1,1)=E；E=1 斜走（2 格）/ E=2 绕正交（3 格）
        var heavyDiag = MakeGrid(2, 2);
        heavyDiag.SetExtraCost(1, 1, 1f);
        var heavyDiagPath = AStarPathfinder.FindPath(heavyDiag, heavyDiag.CellCenter(0, 0), heavyDiag.CellCenter(1, 1),
            new PathfindingOptions { SmoothPath = false });
        heavyDiag.SetExtraCost(1, 1, 2f);
        var heavyDiagPath2 = AStarPathfinder.FindPath(heavyDiag, heavyDiag.CellCenter(0, 0), heavyDiag.CellCenter(1, 1),
            new PathfindingOptions { SmoothPath = false });
        bool heavyDiagOk = heavyDiagPath.Status == NavPathStatus.Found && heavyDiagPath.Cells.Count == 2
                           && Near(heavyDiagPath.Cost, MathF.Sqrt(2f) * 32f)
                           && heavyDiagPath2.Status == NavPathStatus.Found && heavyDiagPath2.Cells.Count == 3
                           && Near(heavyDiagPath2.Cost, 2f * 32f)
                           && Near(heavyDiagPath2.Cost, PolylineLength(heavyDiagPath2.Points));
        Check(heavyDiagOk, "A* 地形额外代价（对角缩放）：2x2 extra(1,1)=1 ⇒ 斜走 2 格 Cost≈sqrt2*32；extra=2 ⇒ 绕正交 3 格 Cost=64（若 extra 不乘 sqrt2 仍会斜走）",
            $"E1 cells={heavyDiagPath.Cells.Count} cost={heavyDiagPath.Cost:0.###}; E2 cells={heavyDiagPath2.Cells.Count} cost={heavyDiagPath2.Cost:0.###}");

        // c) 绕开高代价格：3x3，extra(1,0)=10，4 邻域 (0,0)→(2,0)：下绕 4 步（经 (1,1)）Cost=4*32=128；直穿 g=32+352+32=416
        var avoid = MakeGrid(3, 3);
        avoid.SetExtraCost(1, 0, 10f);
        var avoidPath = AStarPathfinder.FindPath(avoid, avoid.CellCenter(0, 0), avoid.CellCenter(2, 0),
            new PathfindingOptions { SmoothPath = false, AllowDiagonal = false });
        bool avoidOk = avoidPath.Status == NavPathStatus.Found && avoidPath.Cells.All(c => !(c.X == 1 && c.Y == 0))
                       && avoidPath.Cells.Any(c => c == (1, 1))
                       && Near(avoidPath.Cost, 4f * 32f);
        Check(avoidOk, "A* 地形额外代价：A* 绕开高代价格（直穿 g=416 vs 下绕 4 步 Cost=4*32=128，经 (1,1)）",
            $"cells=[{string.Join(" ", avoidPath.Cells.Select(c => $"({c.X},{c.Y})"))}] cost={avoidPath.Cost:0.###}");

        // 2.6 启发函数与权重
        var open = MakeGrid(12, 12);
        var optModes = new[] { HeuristicMode.Manhattan, HeuristicMode.Octile, HeuristicMode.Euclidean, HeuristicMode.Chebyshev, HeuristicMode.Zero };
        bool modesOk = true;
        string modeDetail = string.Empty;
        foreach (var mode in optModes)
        {
            var mp = AStarPathfinder.FindPath(open, open.CellCenter(0, 0), open.CellCenter(11, 11),
                new PathfindingOptions { Heuristic = mode, SmoothPath = false });
            bool ok = mp.Status == NavPathStatus.Found && CellsWalkable(open, mp) && CellsAdjacent(mp.Cells)
                      && Near(mp.Cost, PolylineLength(mp.Points));
            if (!ok) { modesOk = false; modeDetail += $"{mode}:{mp.Status}/{mp.Cost:0.##} "; }
        }
        Check(modesOk, "A* 五种启发函数（Manhattan/Octile/Euclidean/Chebyshev/Zero）均能求出有效路径", modeDetail == "" ? "all-found" : modeDetail);

        var zeroOpt = AStarPathfinder.FindPath(open, open.CellCenter(0, 0), open.CellCenter(11, 11),
            new PathfindingOptions { Heuristic = HeuristicMode.Zero, SmoothPath = false });
        var octOpt = AStarPathfinder.FindPath(open, open.CellCenter(0, 0), open.CellCenter(11, 11),
            new PathfindingOptions { Heuristic = HeuristicMode.Octile, SmoothPath = false });
        Check(zeroOpt.Status == NavPathStatus.Found && Near(zeroOpt.Cost, 11f * MathF.Sqrt(2f) * 32f)
              && Near(octOpt.Cost, 11f * MathF.Sqrt(2f) * 32f),
            "A* Zero 启发=均一代价（最优对角直线 11*sqrt2*32）；Octile 同最优",
            $"zero={zeroOpt.Cost:0.###} octile={octOpt.Cost:0.###} exp({zeroOpt.ExpandedNodes}/{octOpt.ExpandedNodes})");

        // 权重启发（>1 加权）：仍然有效；权重 5 的代价不超过 5×最优（加权 A* 上界）；权重 <1 按 1 处理
        var weightedGrid = MakeGrid(16, 9);
        for (int y = 1; y <= 5; y++) weightedGrid.SetBlocked(8, y, true); // 墙留上下缺口
        Vector2 ws = weightedGrid.CellCenter(0, 4);
        Vector2 wg = weightedGrid.CellCenter(15, 4);
        var w1 = AStarPathfinder.FindPath(weightedGrid, ws, wg, new PathfindingOptions { HeuristicWeight = 1f, SmoothPath = false });
        var w5 = AStarPathfinder.FindPath(weightedGrid, ws, wg, new PathfindingOptions { HeuristicWeight = 5f, SmoothPath = false });
        var wLow = AStarPathfinder.FindPath(weightedGrid, ws, wg, new PathfindingOptions { HeuristicWeight = 0.25f, SmoothPath = false });
        bool weightOk = w1.Status == NavPathStatus.Found && w5.Status == NavPathStatus.Found
                        && CellsWalkable(weightedGrid, w5) && CellsAdjacent(w5.Cells)
                        && w5.Cost >= w1.Cost - Tol && w5.Cost <= 5f * w1.Cost + Tol
                        && Near(wLow.Cost, w1.Cost) && wLow.Status == NavPathStatus.Found;
        Check(weightOk, "A* 权重启发：weight=5 有效且 cost ≤ 5×最优；weight<1 按 1 处理（与最优同代价）",
            $"opt={w1.Cost:0.###} w5={w5.Cost:0.###} low={wLow.Cost:0.###}");

        // 2.7 预算
        var big = MakeGrid(20, 20);
        var budgetPath = AStarPathfinder.FindPath(big, big.CellCenter(0, 0), big.CellCenter(19, 19),
            new PathfindingOptions { MaxExpandedNodes = 3 });
        bool budgetOk = budgetPath.Status == NavPathStatus.BudgetExceeded && !budgetPath.Success
                        && budgetPath.Points.Count == 0 && budgetPath.Cells.Count == 0
                        && !string.IsNullOrEmpty(budgetPath.Error)
                        && budgetPath.ExpandedNodes >= 1 && budgetPath.ExpandedNodes <= 3
                        && !budgetPath.IsPartial;
        Check(budgetOk, "A* 展开预算：MaxExpandedNodes=3 ⇒ BudgetExceeded（无 Points/Cells、有 Error、expanded≤3）",
            Describe(budgetPath) + $" err={(budgetPath.Error ?? "-")}");

        var unlimited = AStarPathfinder.FindPath(big, big.CellCenter(0, 0), big.CellCenter(19, 19),
            new PathfindingOptions { MaxExpandedNodes = 0 });
        Check(unlimited.Status == NavPathStatus.Found && Near(unlimited.Cost, 19f * MathF.Sqrt(2f) * 32f),
            "A* MaxExpandedNodes=0 ⇒ 不限预算，20x20 对角可完成", Describe(unlimited));

        // 2.8 不可达：Partial（默认）与 NoPath
        var walled = MakeGrid(7, 5);
        for (int y = 0; y < 5; y++) walled.SetBlocked(3, y, true); // 整列隔断
        Vector2 ps = walled.CellCenter(1, 2);
        Vector2 pg = walled.CellCenter(5, 2);
        var partial = AStarPathfinder.FindPath(walled, ps, pg);
        bool partialOk = partial.Status == NavPathStatus.Partial && partial.IsPartial && partial.Success
                         && partial.Points.Count >= 2
                         && NearV(partial.Points[0], ps)
                         && partial.Cells.Count >= 2 && CellsWalkable(walled, partial)
                         && NearV(partial.Points[partial.Points.Count - 1], walled.CellCenter(partial.Cells[partial.Cells.Count - 1].X, partial.Cells[partial.Cells.Count - 1].Y))
                         && partial.Cells[partial.Cells.Count - 1].X == 2
                         && Near(partial.Cost, PolylineLength(partial.Points))
                         && SamplesWalkable(walled, partial.Points);
        Check(partialOk, "A* 不可达默认 Partial：Success/IsPartial、首=起点、尾=最接近目标可达格中心（墙前 (2,2) 一带）",
            $"tail={Fmt(partial.Points[partial.Points.Count - 1])} lastCell=({partial.Cells[partial.Cells.Count - 1].X},{partial.Cells[partial.Cells.Count - 1].Y})");

        var noPath = AStarPathfinder.FindPath(walled, ps, pg, new PathfindingOptions { AllowPartialPath = false });
        Check(noPath.Status == NavPathStatus.NoPath && !noPath.Success && !noPath.IsPartial
              && noPath.Points.Count == 0 && noPath.Cells.Count == 0,
            "A* 不可达 AllowPartialPath=false ⇒ NoPath（无 Points/Cells）", Describe(noPath));

        // 2.9 被挡起点/终点吸附
        var snap = MakeGrid(5, 5);
        snap.SetBlocked(0, 0, true); // 起点格被挡：最近候选 (1,0)（y 小优先）
        var snapStart = AStarPathfinder.FindPath(snap, snap.CellCenter(0, 0), snap.CellCenter(4, 4));
        bool snapStartOk = snapStart.Status == NavPathStatus.Found && snapStart.StartSnapped && !snapStart.GoalSnapped
                           && NearV(snapStart.Points[0], snap.CellCenter(1, 0))
                           && snapStart.Cells[0] == (1, 0)
                           && snapStart.RequestedStart == snap.CellCenter(0, 0);
        Check(snapStartOk, "A* 被挡起点吸附：吸附到最近可走格中心（(1,0)）、StartSnapped=true、RequestedStart 保留",
            $"first={Fmt(snapStart.Points[0])} snapped={snapStart.StartSnapped}");

        var snapGoal = MakeGrid(5, 5);
        snapGoal.SetBlocked(4, 4, true);
        var snapGoalPath = AStarPathfinder.FindPath(snapGoal, snapGoal.CellCenter(0, 0), snapGoal.CellCenter(4, 4));
        bool snapGoalOk = snapGoalPath.Status == NavPathStatus.Found && !snapGoalPath.StartSnapped && snapGoalPath.GoalSnapped
                          && NearV(snapGoalPath.Points[snapGoalPath.Points.Count - 1], snapGoal.CellCenter(4, 3))
                          && snapGoalPath.Cells[snapGoalPath.Cells.Count - 1] == (4, 3);
        Check(snapGoalOk, "A* 被挡终点吸附：吸附到 (4,3)（唯一等距候选 y=3<4 不适用；右侧/下侧越界）、GoalSnapped=true",
            $"last={Fmt(snapGoalPath.Points[snapGoalPath.Points.Count - 1])} snapped={snapGoalPath.GoalSnapped}");

        // 越界起点/终点（半径不足）
        var bounded = MakeGrid(5, 5);
        var oobStart = AStarPathfinder.FindPath(bounded, new Vector2(-500f, -500f), bounded.CellCenter(4, 4),
            new PathfindingOptions { NearestWalkableSearchRadius = 2 });
        var oobGoal = AStarPathfinder.FindPath(bounded, bounded.CellCenter(0, 0), new Vector2(500f, 500f),
            new PathfindingOptions { NearestWalkableSearchRadius = 2 });
        var blockedNoSnap = AStarPathfinder.FindPath(snap, snap.CellCenter(0, 0), snap.CellCenter(4, 4),
            new PathfindingOptions { NearestWalkableSearchRadius = 0 });
        Check(oobStart.Status == NavPathStatus.InvalidStart && oobStart.Points.Count == 0
              && oobGoal.Status == NavPathStatus.InvalidGoal && oobGoal.Points.Count == 0
              && blockedNoSnap.Status == NavPathStatus.InvalidStart
              && !string.IsNullOrEmpty(oobStart.Error) && !string.IsNullOrEmpty(oobGoal.Error),
            "A* 越界/被挡且半径不足：InvalidStart / InvalidGoal（无 Points、有 Error）",
            $"oobStart={oobStart.Status} oobGoal={oobGoal.Status} blockedR0={blockedNoSnap.Status}");

        // 2.10 同格
        var same = MakeGrid(5, 5);
        Vector2 cs = same.CellCenter(2, 2);
        Vector2 sameGoal = cs + new Vector2(4f, 5f);
        var samePath = AStarPathfinder.FindPath(same, cs, sameGoal);
        bool sameOk = samePath.Status == NavPathStatus.Found && samePath.Points.Count == 2
                      && NearV(samePath.Points[0], cs) && NearV(samePath.Points[1], sameGoal)
                      && Near(samePath.Cost, Vector2.Distance(cs, sameGoal))
                      && samePath.Cells.Count == 1 && samePath.Cells[0] == (2, 2)
                      && samePath.ExpandedNodes == 0;
        var sameExact = AStarPathfinder.FindPath(same, cs, cs);
        Check(sameOk && sameExact.Status == NavPathStatus.Found && Near(sameExact.Cost, 0f) && sameExact.Points.Count == 2,
            "A* 同格：Found、Points=[start,goal]、Cost=两点距离、Cells=[该格]、expanded=0；同点 Cost=0",
            $"cost={samePath.Cost:0.###} pts={samePath.Points.Count} cells={samePath.Cells.Count}");

        // 2.11 无效网格
        var invalid = AStarPathfinder.FindPath(null!, Vector2.Zero, new Vector2(32f, 32f));
        var invalidCells = AStarPathfinder.FindPathCells(null!, 0, 0, 1, 1);
        Check(invalid.Status == NavPathStatus.InvalidGrid && invalid.Points.Count == 0 && !string.IsNullOrEmpty(invalid.Error)
              && invalidCells.Status == NavPathStatus.InvalidGrid,
            "A* grid=null ⇒ InvalidGrid（FindPath/FindPathCells）", $"status={invalid.Status}");

        // 2.12 FindPathCells 与 FindPath 等价
        var cellGrid = MakeGrid(8, 6);
        cellGrid.SetBlocked(3, 0, true);
        cellGrid.SetBlocked(3, 1, true);
        cellGrid.SetBlocked(3, 2, true);
        var byCells = AStarPathfinder.FindPathCells(cellGrid, 0, 2, 7, 2);
        var byWorld = AStarPathfinder.FindPath(cellGrid, cellGrid.CellCenter(0, 2), cellGrid.CellCenter(7, 2));
        bool cellsEq = byCells.Status == byWorld.Status && byCells.Cells.Count == byWorld.Cells.Count
                       && byCells.Points.Count == byWorld.Points.Count && Near(byCells.Cost, byWorld.Cost)
                       && byCells.Cells.SequenceEqual(byWorld.Cells)
                       && byCells.Cells[0] == (0, 2) && byCells.Cells[byCells.Cells.Count - 1] == (7, 2);
        Check(cellsEq, "A* FindPathCells 等价于以格中心调用 FindPath（含绕墙）",
            $"cells={byCells.Cells.Count} cost={byCells.Cost:0.###}");

        // 2.13 确定性：重复调用 / 克隆网格 / 多启发
        var detGrid = MakeGrid(12, 9);
        for (int y = 1; y <= 6; y++) detGrid.SetBlocked(5, y, true);
        for (int x = 6; x <= 9; x++) detGrid.SetBlocked(x, 3, true);
        Vector2 ds = detGrid.CellCenter(0, 0);
        Vector2 dg = detGrid.CellCenter(11, 8);
        var d1 = AStarPathfinder.FindPath(detGrid, ds, dg);
        var d2 = AStarPathfinder.FindPath(detGrid, ds, dg);
        var d3 = AStarPathfinder.FindPath(detGrid.Clone(), ds, dg);
        bool detOk = d1.Status == NavPathStatus.Found && d1.Cells.SequenceEqual(d2.Cells)
                     && d1.Points.SequenceEqual(d2.Points) && d1.Cost == d2.Cost && d1.ExpandedNodes == d2.ExpandedNodes
                     && d1.Cells.SequenceEqual(d3.Cells) && d1.Points.SequenceEqual(d3.Points) && d1.Cost == d3.Cost;
        Check(detOk, "A* 确定性：同输入重复调用 / Clone 网格 ⇒ Cells/Points/Cost/ExpandedNodes 完全一致",
            $"cells={d1.Cells.Count} cost={d1.Cost:0.###} exp={d1.ExpandedNodes}");

        // 2.14 路径不变量（大量用例统一校验）
        bool invariants = true;
        string invDetail = "-";
        var cases = new List<(NavGrid G, Vector2 S, Vector2 Goal, PathfindingOptions? O)>
        {
            (maze, maze.CellCenter(1, 1), maze.CellCenter(7, 1), null),
            (detGrid, ds, dg, null),
            (detGrid, ds, dg, new PathfindingOptions { SmoothPath = false }),
            (cutDetour, cutDetour.CellCenter(0, 0), cutDetour.CellCenter(1, 1), null),
            (avoid, avoid.CellCenter(0, 0), avoid.CellCenter(2, 0), new PathfindingOptions { AllowDiagonal = false }),
            (weightedGrid, ws, wg, new PathfindingOptions { HeuristicWeight = 3f }),
        };
        foreach (var c in cases)
        {
            var p = AStarPathfinder.FindPath(c.G, c.S, c.Goal, c.O);
            bool ok = p.Success && p.Points.Count >= 2
                      && p.Cells.Count >= 2 && CellsAdjacent(p.Cells) && CellsWalkable(c.G, p)
                      && SamplesWalkable(c.G, p.Points)
                      && Near(p.Points[0].X, c.S.X, 0.01f) && Near(p.Points[0].Y, c.S.Y, 0.01f)
                      && Near(p.Points[p.Points.Count - 1].X, c.Goal.X, 0.01f) && Near(p.Points[p.Points.Count - 1].Y, c.Goal.Y, 0.01f)
                      && Near(p.Cost, PolylineLength(p.Points), 0.01f)
                      && p.GridVersion == c.G.Version;
            if (!ok) { invariants = false; invDetail = $"{p.Status} pts={p.Points.Count} cells={p.Cells.Count}"; break; }
        }
        Check(invariants, "A* 路径不变量：Found 路径首尾=请求点、Cells 相邻且可走、折线采样均在可走格、Cost=折线长",
            invDetail);
    }

    // ======================================================================
    //  3. 路径平滑与视线
    // ======================================================================
    private static void SectionSmoothing()
    {
        Console.WriteLine("--- ai: smooth ---");

        // 3.1 视线基础：畅通/阻挡/端点
        var los = MakeGrid(5, 1);
        los.SetBlocked(2, 0, true);
        var open5 = MakeGrid(5, 1);
        bool losBasic = PathSmoother.HasLineOfSight(open5, open5.CellCenter(0, 0), open5.CellCenter(4, 0))
                        && !PathSmoother.HasLineOfSight(los, los.CellCenter(0, 0), los.CellCenter(4, 0))
                        && !PathSmoother.HasLineOfSight(los, los.CellCenter(2, 0), los.CellCenter(4, 0))
                        && !PathSmoother.HasLineOfSight(los, los.CellCenter(0, 0), los.CellCenter(2, 0))
                        && PathSmoother.HasLineOfSight(los, los.CellCenter(1, 0), los.CellCenter(1, 0))
                        && !PathSmoother.HasLineOfSight(los, los.CellCenter(2, 0), los.CellCenter(2, 0))
                        && !PathSmoother.HasLineOfSight(los, new Vector2(-10f, 16f), los.CellCenter(0, 0));
        Check(losBasic, "SMOOTH 视线基础：直线畅通 true；中间阻挡 false；端点阻挡 false；同一可走格 true；同一阻挡格 false；越界 false",
            "-");

        // 3.2 视线反向（阻挡/斜穿角）对称
        var corner = MakeGrid(2, 2);
        corner.SetBlocked(1, 0, true);
        corner.SetBlocked(0, 1, true);
        Vector2 ca = corner.CellCenter(0, 0);
        Vector2 cb = corner.CellCenter(1, 1);
        bool losCornerPrevent = PathSmoother.HasLineOfSight(corner, ca, cb, preventCornerCutting: true);
        bool losCornerAllow = PathSmoother.HasLineOfSight(corner, ca, cb, preventCornerCutting: false);
        bool losCornerReversePrevent = PathSmoother.HasLineOfSight(corner, cb, ca, preventCornerCutting: true);
        bool losCornerReverseAllow = PathSmoother.HasLineOfSight(corner, cb, ca, preventCornerCutting: false);
        Check(!losCornerPrevent && losCornerAllow && !losCornerReversePrevent && losCornerReverseAllow,
            "SMOOTH 视线斜穿角（2x2 两正交邻格阻挡）：防切角 false（正反一致）；允许切角 true（正反一致）",
            $"fwd={losCornerPrevent}/{losCornerAllow} rev={losCornerReversePrevent}/{losCornerReverseAllow}");

        var losWall = MakeGrid(9, 5);
        for (int y = 0; y < 4; y++) losWall.SetBlocked(4, y, true);
        bool symOk = true;
        var symCases = new (Vector2 A, Vector2 B)[]
        {
            (losWall.CellCenter(0, 0), losWall.CellCenter(8, 0)),
            (losWall.CellCenter(0, 4), losWall.CellCenter(8, 4)),
            (losWall.CellCenter(2, 1), losWall.CellCenter(6, 3)),
            (losWall.CellCenter(0, 3), losWall.CellCenter(4, 4)),
        };
        foreach (var sc in symCases)
        {
            if (PathSmoother.HasLineOfSight(losWall, sc.A, sc.B) != PathSmoother.HasLineOfSight(losWall, sc.B, sc.A)) { symOk = false; break; }
        }
        Check(symOk, "SMOOTH 视线对称性（阻挡/斜穿角各场景 from→to 与 to→from 一致）", "-");

        // 线段穿过阻挡格中心 ⇒ 任何切角设置都 false
        var midBlock = MakeGrid(3, 3);
        midBlock.SetBlocked(1, 1, true);
        bool midBlocked = !PathSmoother.HasLineOfSight(midBlock, midBlock.CellCenter(0, 0), midBlock.CellCenter(2, 2))
                          && !PathSmoother.HasLineOfSight(midBlock, midBlock.CellCenter(0, 0), midBlock.CellCenter(2, 2), preventCornerCutting: false);
        Check(midBlocked, "SMOOTH 视线穿过阻挡格中心：无论切角设置均 false", "-");

        // 3.3 Smooth：端点保持 / 点数减少 / 不穿墙不切角
        var open = MakeGrid(10, 10);
        var rawPts = new List<Vector2> { open.CellCenter(0, 0), open.CellCenter(1, 0), open.CellCenter(2, 0), open.CellCenter(3, 0), open.CellCenter(4, 0) };
        var smoothed = PathSmoother.Smooth(open, rawPts);
        Check(smoothed.Count == 2 && NearV(smoothed[0], rawPts[0]) && NearV(smoothed[1], rawPts[4]),
            "SMOOTH 开阔地共线点列 ⇒ 拉直为 2 点且首尾端点保持",
            $"pts={smoothed.Count}");

        var stairGrid = MakeGrid(8, 8);
        var stairRaw = new List<Vector2>();
        for (int i = 0; i < 8; i++) stairRaw.Add(stairGrid.CellCenter(i, i));
        var stairSmooth = PathSmoother.Smooth(stairGrid, stairRaw);
        bool stairOk = stairSmooth.Count == 2 && NearV(stairSmooth[0], stairRaw[0]) && NearV(stairSmooth[1], stairRaw[7])
                       && PathSmoother.HasLineOfSight(stairGrid, stairSmooth[0], stairSmooth[1]);
        Check(stairOk, "SMOOTH 开阔地楼梯形路径 ⇒ 拉直为 2 点（对角线视线畅通）", $"pts={stairSmooth.Count}");

        // 绕墙：平滑后每个保留段都满足视线，且采样不穿墙
        var wallGrid = MakeGrid(9, 7);
        for (int y = 0; y < 5; y++) wallGrid.SetBlocked(4, y, true);
        var wallPath = AStarPathfinder.FindPath(wallGrid, wallGrid.CellCenter(1, 1), wallGrid.CellCenter(7, 1));
        bool segLos = true;
        for (int i = 1; i < wallPath.Points.Count; i++)
        {
            if (!PathSmoother.HasLineOfSight(wallGrid, wallPath.Points[i - 1], wallPath.Points[i])) { segLos = false; break; }
        }
        Check(segLos && SamplesWalkable(wallGrid, wallPath.Points) && wallPath.Points.Count < wallPath.Cells.Count,
            "SMOOTH 绕墙路径：平滑后每段均有视线、采样不穿墙、点数 < 格数",
            $"pts={wallPath.Points.Count} cells={wallPath.Cells.Count}");

        // 防切角的平滑不得在拐角处切角：3x3 只挡 (1,0)，(0,0)→(0,1)→(1,1) 合法绕行
        var cornerGrid = MakeGrid(3, 3);
        cornerGrid.SetBlocked(1, 0, true);
        var cornerRaw = new List<Vector2> { cornerGrid.CellCenter(0, 0), cornerGrid.CellCenter(0, 1), cornerGrid.CellCenter(1, 1) };
        var cornerSmooth = PathSmoother.Smooth(cornerGrid, cornerRaw, preventCornerCutting: true);
        var cornerSmoothAllow = PathSmoother.Smooth(cornerGrid, cornerRaw, preventCornerCutting: false);
        bool cornerOk = cornerSmooth.Count == 3
                        && NearV(cornerSmooth[0], cornerRaw[0]) && NearV(cornerSmooth[cornerSmooth.Count - 1], cornerRaw[2])
                        && SamplesWalkable(cornerGrid, cornerSmooth);
        bool cornerSegLos = true;
        for (int i = 1; i < cornerSmooth.Count; i++)
        {
            if (!PathSmoother.HasLineOfSight(cornerGrid, cornerSmooth[i - 1], cornerSmooth[i], preventCornerCutting: true)) { cornerSegLos = false; break; }
        }
        bool cornerAllowOk = cornerSmoothAllow.Count == 2
                             && NearV(cornerSmoothAllow[0], cornerRaw[0]) && NearV(cornerSmoothAllow[1], cornerRaw[2]);
        Check(cornerOk && cornerSegLos && cornerAllowOk,
            "SMOOTH 拐角：3x3 挡 (1,0) 时 防切角 ⇒ 保留 (0,1) 绕行 3 点（每段 LOS 成立、采样可走）；允许切角 ⇒ 直接拉直为 2 点",
            $"prevent={cornerSmooth.Count} allow={cornerSmoothAllow.Count}");

        // 退化输入
        var one = PathSmoother.Smooth(open, new List<Vector2> { open.CellCenter(2, 2) });
        var none = PathSmoother.Smooth(open, new List<Vector2>());
        var blockedRaw = new List<Vector2> { open.CellCenter(0, 0), open.CellCenter(9, 0) };
        Check(one.Count == 1 && NearV(one[0], open.CellCenter(2, 2)) && none.Count == 0,
            "SMOOTH 退化输入：单点原样、空列表空（不抛）", $"one={one.Count} none={none.Count}");

        // maxIterations <= 0：返回原始点副本（不拉直）
        var noIter = PathSmoother.Smooth(open, rawPts, maxIterations: 0);
        Check(noIter.Count == rawPts.Count && noIter.SequenceEqual(rawPts), "SMOOTH maxIterations<=0 ⇒ 原样返回原始点副本",
            $"pts={noIter.Count}");

        // 反向：平滑后从终点回看也有视线（对称性）
        bool reverseLos = true;
        for (int i = 1; i < wallPath.Points.Count; i++)
        {
            if (!PathSmoother.HasLineOfSight(wallGrid, wallPath.Points[i], wallPath.Points[i - 1])) { reverseLos = false; break; }
        }
        Check(reverseLos, "SMOOTH 平滑段反向视线一致（平滑结果不依赖方向）", "-");
    }

    // ======================================================================
    //  4. .ainav IO
    // ======================================================================
    private static void SectionNavIo()
    {
        Console.WriteLine("--- ai: ainav io ---");

        Check(NavGridAssetIO.FormatVersion == 1 && NavGridAssetIO.Extension == ".ainav",
            "AINAV 常量：FormatVersion=1 / Extension=.ainav", $"{NavGridAssetIO.FormatVersion}/{NavGridAssetIO.Extension}");

        // 4.1 往返（blocked、costs、配置、origin、cellSize）
        var g = new NavGrid(8, 6, 24f, new Vector2(10f, 20f));
        g.SetBlocked(2, 1, true);
        g.SetBlocked(7, 5, true);
        g.SetExtraCost(3, 4, 2.5f);
        g.SetExtraCost(0, 0, 0.5f);
        g.SetExtraCost(2, 1, 9f); // 非可走格：序列化忽略
        g.AllowDiagonal = false;
        g.PreventCornerCutting = false;
        string json = NavGridAssetIO.ToJson(g, "Arena");
        bool jsonShape = json.Contains("\"format\"") && json.Contains("\"name\"") && json.Contains("Arena")
                         && json.Contains("\"width\": 8") && json.Contains("\"height\": 6")
                         && json.Contains("\"cells\"") && json.Contains("\"costs\"")
                         && json.Contains("\"allowDiagonal\": false") && json.Contains("\"preventCornerCutting\": false");
        var back = NavGridAssetIO.FromJson(json, "Fallback");
        bool roundOk = back.Width == 8 && back.Height == 6 && Near(back.CellSize, 24f) && back.Origin == new Vector2(10f, 20f)
                       && !back.AllowDiagonal && !back.PreventCornerCutting
                       && !back.IsWalkable(2, 1) && !back.IsWalkable(7, 5) && back.IsWalkable(0, 0)
                       && Near(back.GetExtraCost(3, 4), 2.5f) && Near(back.GetExtraCost(0, 0), 0.5f)
                       && near0(back.GetExtraCost(2, 1)) && back.Version == 1
                       && back.WalkableCount == 46 && back.BlockedCount == 2;

        Check(jsonShape && roundOk, "AINAV 往返：blocked/costs/allowDiagonal/preventCornerCutting/cellSize/origin/width/height 全部保留",
            $"walk={back.WalkableCount} blocked={back.BlockedCount} cost34={back.GetExtraCost(3, 4)}");

        // 紧凑 JSON 也可解析
        string compact = NavGridAssetIO.ToJson(g, "Arena", indented: false);
        var fromCompact = NavGridAssetIO.FromJson(compact);
        Check(!compact.Contains("\n") && fromCompact.Width == 8 && !fromCompact.IsWalkable(2, 1)
              && Near(fromCompact.GetExtraCost(3, 4), 2.5f),
            "AINAV indented=false 紧凑输出可往返", $"len={compact.Length}");

        // 4.2 容错：行不足/超长/缺行/0-1 字符/未知字符/format 高版本
        var wShort = new List<string>();
        string shortJson = "{\"format\":1,\"name\":\"T\",\"width\":4,\"height\":2,\"cells\":[\"..\",\"####\"]}";
        var shortGrid = NavGridAssetIO.FromJson(shortJson, "T", wShort);
        Check(shortGrid.Width == 4 && shortGrid.Height == 2
              && shortGrid.IsWalkable(0, 0) && shortGrid.IsWalkable(1, 0) && shortGrid.IsWalkable(2, 0) && shortGrid.IsWalkable(3, 0)
              && !shortGrid.IsWalkable(0, 1) && !shortGrid.IsWalkable(3, 1)
              && wShort.Count >= 1 && wShort.Any(w => w.Contains("长度")),
            "AINAV 容错：cells 行长度不足 ⇒ 补 '.' + warning",
            $"warn={wShort.Count}");

        var wLong = new List<string>();
        string longJson = "{\"format\":1,\"width\":2,\"height\":2,\"cells\":[\"....#\",\"..\"]}";
        var longGrid = NavGridAssetIO.FromJson(longJson, "T", wLong);
        Check(longGrid.IsWalkable(0, 0) && longGrid.IsWalkable(1, 0) && longGrid.IsWalkable(0, 1) && longGrid.IsWalkable(1, 1)
              && wLong.Any(w => w.Contains("截断") || w.Contains("大于")),
            "AINAV 容错：cells 行超长 ⇒ 截断 + warning（第 1 行第 3 字符 '#' 被截掉）",
            $"warn={wLong.Count}");

        var wMissing = new List<string>();
        string missingJson = "{\"format\":1,\"width\":3,\"height\":3,\"cells\":[\"#..\"]}";
        var missingGrid = NavGridAssetIO.FromJson(missingJson, "T", wMissing);
        Check(missingGrid.Height == 3 && !missingGrid.IsWalkable(0, 0) && missingGrid.IsWalkable(1, 1) && missingGrid.IsWalkable(2, 2)
              && wMissing.Any(w => w.Contains("缺行") || w.Contains("缺少")),
            "AINAV 容错：缺行 ⇒ 全部可走补全 + warning",
            $"warn={wMissing.Count}");

        var wBits = new List<string>();
        string bitsJson = "{\"format\":1,\"width\":3,\"height\":1,\"cells\":[\"1.0\"]}";
        var bitsGrid = NavGridAssetIO.FromJson(bitsJson, "T", wBits);
        Check(!bitsGrid.IsWalkable(0, 0) && bitsGrid.IsWalkable(1, 0) && bitsGrid.IsWalkable(2, 0),
            "AINAV 容错：'1'=阻挡、'0'=可走 与 '#'/'.' 等价（无 warning）",
            $"warn={wBits.Count}");

        var wFormat = new List<string>();
        string v2Json = "{\"format\":2,\"name\":\"Future\",\"width\":2,\"height\":1,\"cells\":[\".#\"]}";
        var v2Grid = NavGridAssetIO.FromJson(v2Json, "T", wFormat);
        Check(v2Grid.Width == 2 && !v2Grid.IsWalkable(1, 0) && wFormat.Any(w => w.Contains("format")),
            "AINAV 容错：format=2（更高版本）⇒ warning 但尽量解析",
            $"warn={(wFormat.Count > 0 ? wFormat[0] : "-")}");
        var noFormatWarnings = new List<string>();
        var noFormatGrid = NavGridAssetIO.FromJson("{\"width\":2,\"height\":1,\"cells\":[\"..\"]}", null, noFormatWarnings);
        Check(noFormatGrid.Width == 2 && noFormatWarnings.Count == 0,
            "AINAV 容错：format 缺失接受且无 warning", $"warn={noFormatWarnings.Count}");

        var wCosts = new List<string>();
        string badCosts = "{\"format\":1,\"width\":3,\"height\":2,\"cells\":[\"..#\",\"...\"],\"costs\":[{\"x\":0,\"y\":0,\"cost\":2.0},{\"x\":2,\"y\":0,\"cost\":5.0},{\"x\":9,\"y\":9,\"cost\":1.0},{\"x\":1,\"y\":0,\"cost\":-1.0},{\"x\":1,\"y\":1}]}";
        var badCostsGrid = NavGridAssetIO.FromJson(badCosts, "T", wCosts);
        Check(Near(badCostsGrid.GetExtraCost(0, 0), 2f) && near0(badCostsGrid.GetExtraCost(2, 0))
              && near0(badCostsGrid.GetExtraCost(1, 0)) && near0(badCostsGrid.GetExtraCost(1, 1))
              && wCosts.Count >= 2,
            "AINAV 容错：costs 越界/负值/缺 cost 条目 ⇒ 忽略 + warning；非可走格条目静默忽略",
            $"warn={wCosts.Count}");

        // 4.3 坏输入：FromJson 抛、Try* 返回 null + warning
        var wBad = new List<string>();
        bool fromThrows = Throws<Exception>(() => NavGridAssetIO.FromJson("{not json", "Bad"))
                          && Throws<Exception>(() => NavGridAssetIO.FromJson("{\"width\":0,\"height\":2,\"cells\":[]}"))
                          && Throws<Exception>(() => NavGridAssetIO.FromJson("{\"width\":2,\"height\":2}"))
                          && Throws<Exception>(() => NavGridAssetIO.FromJson("[]", "Bad"));
        var tryNull = NavGridAssetIO.TryFromJson("{not json", "Bad", wBad);
        var tryNull2 = NavGridAssetIO.TryFromJson("{\"width\":-1,\"height\":2,\"cells\":[]}", "Bad", wBad);
        var tryNull3 = NavGridAssetIO.TryFromJson(null!, "Bad", wBad);
        var tryBytesNull = NavGridAssetIO.TryLoadFromBytes(new byte[] { 1, 2, 3, 4 }, "BadBytes", wBad);
        var tryBytesEmpty = NavGridAssetIO.TryLoadFromBytes(Array.Empty<byte>(), "EmptyBytes", wBad);
        Check(fromThrows && tryNull == null && tryNull2 == null && tryNull3 == null
              && tryBytesNull == null && tryBytesEmpty == null && wBad.Count >= 5,
            "AINAV 坏输入：FromJson 抛异常；TryFromJson/TryLoadFromBytes 返回 null 且不抛 + warning",
            $"warn={wBad.Count}");

        // BOM 容忍（字节与字符串两种形式）
        byte[] goodBytes = Encoding.UTF8.GetBytes("{\"format\":1,\"width\":2,\"height\":1,\"cells\":[\"#.\"]}");
        byte[] bomBytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(goodBytes).ToArray();
        var wBom = new List<string>();
        var bomGrid = NavGridAssetIO.TryLoadFromBytes(bomBytes, "BomGrid", wBom);
        var fromBomString = NavGridAssetIO.FromJson(((char)0xFEFF) + "{\"width\":2,\"height\":1,\"cells\":[\".#\"]}", "Bom");
        Check(bomGrid != null && !bomGrid.IsWalkable(0, 0) && bomGrid.IsWalkable(1, 0) && wBom.Count == 0
              && !fromBomString.IsWalkable(1, 0),
            "AINAV UTF-8 BOM：TryLoadFromBytes 跳过 BOM；FromJson 亦容忍 U+FEFF 开头",
            $"warn={wBom.Count}");

        // 4.4 文件读写往返 + 缺失文件
        string tmpDir = Path.Combine(Path.GetTempPath(), "stoneengine-ai-cv-" + Guid.NewGuid().ToString("N"));
        string navFile = Path.Combine(tmpDir, "nested", "arena.ainav");
        try
        {
            NavGridAssetIO.SaveToFile(navFile, g, "ArenaFile");
            bool exists = File.Exists(navFile);
            var loaded = NavGridAssetIO.LoadFromFile(navFile);
            bool fileOk = exists && loaded.Width == 8 && loaded.Height == 6
                          && !loaded.IsWalkable(2, 1) && Near(loaded.GetExtraCost(3, 4), 2.5f);
            var wMissingFile = new List<string>();
            bool missingThrows = Throws<FileNotFoundException>(() => NavGridAssetIO.LoadFromFile(Path.Combine(tmpDir, "nope.ainav"), wMissingFile));
            Check(fileOk && missingThrows, "AINAV 文件：SaveToFile 自动建目录 / LoadFromFile 往返；缺失文件抛 FileNotFoundException",
                $"exists={exists} missingThrows={missingThrows}");
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
        }
    }

    private static bool near0(float v) => MathF.Abs(v) <= 1e-6f;

    // ===== 组件/接线/绑定测试共用助手 =====

    private static void StepComp(UpdateableComponent comp, float dt)
        => ((IUpdatableDriver)comp).Update(Frame(dt));

    private static ScenePropertyAttribute? PropAttr(Type type, string name)
        => type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetCustomAttribute<ScenePropertyAttribute>();

    private static bool HasSceneProp(Type type, string name, ScenePropertyAssetType assetType)
    {
        var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        var attr = prop?.GetCustomAttribute<ScenePropertyAttribute>();
        return prop != null && prop.CanRead && prop.CanWrite && attr != null && attr.AssetType == assetType
               && !string.IsNullOrWhiteSpace(attr.Label) && !string.IsNullOrWhiteSpace(attr.Category);
    }

    private static bool AllSceneProps(Type type, string category, params string[] names)
    {
        foreach (string name in names)
        {
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            var attr = prop?.GetCustomAttribute<ScenePropertyAttribute>();
            if (prop == null || !prop.CanRead || !prop.CanWrite || attr == null) return false;
            if (attr.Category != category || string.IsNullOrWhiteSpace(attr.Label)) return false;
        }
        return true;
    }

    private static bool RangedProps(Type type, params string[] names)
    {
        foreach (string name in names)
        {
            var attr = PropAttr(type, name);
            if (attr == null || !(attr.Min < attr.Max) || !(attr.Step > 0)) return false;
        }
        return true;
    }

    // ======================================================================
    //  5. PathfindingService：排队 / 分帧 / 回调 / 取消 / 预算 / 选项
    // ======================================================================
    private static void SectionPathfindingService()
    {
        Console.WriteLine("--- ai: pathfinding service ---");

        var svc = new PathfindingService();
        Check(svc is IPathfindingService && svc.MaxRequestsPerFrame == 4 && svc.MaxExpandedNodesPerFrame == 12000
              && svc.PendingCount == 0 && svc.DefaultOptions != null,
            "PFSVC 默认值：MaxRequestsPerFrame=4 / MaxExpandedNodesPerFrame=12000 / Pending=0 / DefaultOptions 非空",
            $"req={svc.MaxRequestsPerFrame} exp={svc.MaxExpandedNodesPerFrame}");

        var grid = MakeGrid(6, 6);
        Vector2 s = grid.CellCenter(0, 0);
        Vector2 t = grid.CellCenter(5, 5);
        var sync = svc.FindPath(grid, s, t);
        var direct = AStarPathfinder.FindPath(grid, s, t);
        Check(sync.Status == direct.Status && sync.Cells.SequenceEqual(direct.Cells) && Near(sync.Cost, direct.Cost)
              && svc.PendingCount == 0,
            "PFSVC 同步 FindPath：等价 AStarPathfinder 且不入队", Describe(sync));

        // 5.1 单请求完整生命周期 + 同步回调
        bool callbackSawCompleted = false, callbackSawZeroPending = false;
        var callbacks = new List<NavPath>();
        PathRequestHandle? h1 = null;
        h1 = svc.Request(grid, s, t, null, p =>
        {
            callbacks.Add(p);
            callbackSawCompleted = h1 != null && h1.IsCompleted && !h1.IsPending && ReferenceEquals(h1.Result, p);
            callbackSawZeroPending = svc.PendingCount == 0;
        });
        bool enqueued = h1.Id >= 1 && h1.IsPending && !h1.IsCompleted && !h1.IsCancelled && h1.Result == null && svc.PendingCount == 1;
        int done1 = svc.Update();
        bool completed = done1 == 1 && h1.IsCompleted && !h1.IsPending && !h1.IsCancelled && h1.Result != null
                         && h1.Result.Status == NavPathStatus.Found && callbacks.Count == 1 && ReferenceEquals(callbacks[0], h1.Result)
                         && callbackSawCompleted && callbackSawZeroPending && svc.PendingCount == 0;
        int doneAgain = svc.Update();
        Check(enqueued && completed && doneAgain == 0 && callbacks.Count == 1,
            "PFSVC 单请求：Request 入队(Pending/Result=null) → Update 执行 1 次 → 回调同步触发(已完成状态) → 再次 Update=0 不重复回调",
            $"done={done1} again={doneAgain} cb={callbacks.Count}");

        // 5.2 按 MaxRequestsPerFrame 分帧（FIFO 顺序）
        var svc2 = new PathfindingService { MaxRequestsPerFrame = 2 };
        var order = new List<int>();
        var handles = new List<PathRequestHandle>();
        for (int i = 0; i < 5; i++)
        {
            int idx = i;
            handles.Add(svc2.Request(grid, s, t, null, _ => order.Add(idx)));
        }
        bool idsUnique = handles.Select(h => h.Id).Distinct().Count() == 5;
        int u1 = svc2.Update();
        int pending1 = svc2.PendingCount;
        int cb1 = order.Count;
        int u2 = svc2.Update();
        int pending2 = svc2.PendingCount;
        int u3 = svc2.Update();
        int pending3 = svc2.PendingCount;
        int u4 = svc2.Update();
        bool frameOk = idsUnique && u1 == 2 && pending1 == 3 && cb1 == 2
                       && u2 == 2 && pending2 == 1 && u3 == 1 && pending3 == 0 && u4 == 0
                       && order.SequenceEqual(new[] { 0, 1, 2, 3, 4 })
                       && handles.All(h => h.IsCompleted && h.Result != null && h.Result.Status == NavPathStatus.Found);
        Check(frameOk, "PFSVC 分帧：5 请求 / MaxRequestsPerFrame=2 ⇒ 2+2+1 完成、PendingCount 3→1→0、FIFO 顺序、Id 唯一",
            $"u={u1},{u2},{u3},{u4} pending={pending1},{pending2},{pending3} order=[{string.Join(",", order)}]");

        // 5.3 MaxRequestsPerFrame<=0 本帧不处理
        var svc3 = new PathfindingService { MaxRequestsPerFrame = 0 };
        var hZero = svc3.Request(grid, s, t, null, _ => { });
        int z1 = svc3.Update();
        int zPending = svc3.PendingCount;
        bool zWasPending = hZero.IsPending;
        svc3.MaxRequestsPerFrame = 1;
        int z2 = svc3.Update();
        Check(z1 == 0 && zPending == 1 && zWasPending && z2 == 1 && hZero.IsCompleted,
            "PFSVC MaxRequestsPerFrame=0 ⇒ 本帧不处理（Pending 保留）；改为 1 后完成", $"z1={z1} pending={zPending} z2={z2}");

        // 5.4 取消：不执行、不回调、不占名额；重复取消/跨服务取消安全
        var svc4 = new PathfindingService { MaxRequestsPerFrame = 10 };
        int cbA = 0, cbB = 0, cbC = 0;
        var hA = svc4.Request(grid, s, t, null, _ => cbA++);
        var hB = svc4.Request(grid, s, t, null, _ => cbB++);
        var hC = svc4.Request(grid, s, t, null, _ => cbC++);
        svc4.Cancel(hA);
        svc4.Cancel(hA);
        bool cancelState = hA.IsCancelled && !hA.IsPending && !hA.IsCompleted && hA.Result == null && svc4.PendingCount == 2;
        svc4.Cancel(hC);
        int pendBefore = svc4.PendingCount;
        int done4 = svc4.Update();
        bool cancelOk = cancelState && pendBefore == 1 && done4 == 1 && cbA == 0 && cbB == 1 && cbC == 0
                        && hA.Result == null && !hA.IsCompleted && hB.IsCompleted && hC.IsCancelled && !hC.IsCompleted
                        && svc4.PendingCount == 0;
        svc4.Cancel(hB);
        bool completedCancelIgnored = hB.IsCompleted && !hB.IsCancelled && hB.Result != null;
        var other = new PathfindingService();
        var hOther = other.Request(grid, s, t, null, _ => { });
        svc4.Cancel(hOther);
        bool foreignIgnored = hOther.IsPending && !hOther.IsCancelled && other.PendingCount == 1;
        other.Clear();
        Check(cancelOk && completedCancelIgnored && foreignIgnored,
            "PFSVC 取消：IsCancelled/不回调/不占名额；重复取消与已完成取消安全；跨服务取消忽略",
            $"done={done4} cbA={cbA} cbB={cbB} cbC={cbC} pend={pendBefore}");

        // 5.5 Clear：全部标记取消、不回调
        var svc5 = new PathfindingService { MaxRequestsPerFrame = 10 };
        int cbClear = 0;
        var cl1 = svc5.Request(grid, s, t, null, _ => cbClear++);
        var cl2 = svc5.Request(grid, s, t, null, _ => cbClear++);
        svc5.Clear();
        int clearPending = svc5.PendingCount;
        int clearDone = svc5.Update();
        Check(clearPending == 0 && clearDone == 0 && cbClear == 0
              && cl1.IsCancelled && cl2.IsCancelled && !cl1.IsPending && !cl2.IsPending && cl1.Result == null,
            "PFSVC Clear：队列清空、待处理句柄标记取消、不触发回调", $"pending={clearPending} done={clearDone} cb={cbClear}");

        // 5.6 帧展开预算：MaxExpandedNodesPerFrame 提前停止（已处理≥1 后累计展开≥预算即停）
        var big = MakeGrid(20, 20);
        var svc6 = new PathfindingService { MaxRequestsPerFrame = 10, MaxExpandedNodesPerFrame = 5 };
        var hs6 = new List<PathRequestHandle>();
        for (int i = 0; i < 3; i++) hs6.Add(svc6.Request(big, big.CellCenter(0, 0), big.CellCenter(19, 19)));
        int e1 = svc6.Update();
        int ep1 = svc6.PendingCount;
        int e2 = svc6.Update();
        int ep2 = svc6.PendingCount;
        int e3 = svc6.Update();
        bool expandedBudgetOk = e1 == 1 && ep1 == 2 && e2 == 1 && ep2 == 1 && e3 == 1 && svc6.PendingCount == 0
                                && hs6.All(h => h.IsCompleted && h.Result != null && h.Result.Status == NavPathStatus.Found
                                                && h.Result.ExpandedNodes >= 5);
        Check(expandedBudgetOk, "PFSVC 帧展开预算：MaxExpandedNodesPerFrame=5、3 个大网格请求 ⇒ 每帧只处理 1 个（即使 MaxRequestsPerFrame=10）",
            $"u={e1},{e2},{e3} pending={ep1},{ep2} exp0={hs6[0].Result?.ExpandedNodes}");

        // 5.7 每请求选项/DefaultOptions/MaxExpandedNodes 尊重调用方
        var svc7 = new PathfindingService { MaxRequestsPerFrame = 10 };
        var optNoSmooth = new PathfindingOptions { SmoothPath = false };
        var hOpt = svc7.Request(grid, s, t, optNoSmooth);
        var svc7b = new PathfindingService { MaxRequestsPerFrame = 10, DefaultOptions = new PathfindingOptions { AllowDiagonal = false, SmoothPath = false } };
        var hDef = svc7b.Request(grid, s, t);
        var hBudget = svc7.Request(big, big.CellCenter(0, 0), big.CellCenter(19, 19), new PathfindingOptions { MaxExpandedNodes = 2 });
        var hInvalid = svc7.Request(null!, s, t);
        svc7.Update();
        svc7b.Update();
        bool optOk = hOpt.IsCompleted && hOpt.Result != null && hOpt.Result.Status == NavPathStatus.Found
                     && hOpt.Result.Points.Count == hOpt.Result.Cells.Count
                     && hDef.IsCompleted && hDef.Result != null && hDef.Result.Cells.Count == 11
                     && hBudget.IsCompleted && hBudget.Result != null && hBudget.Result.Status == NavPathStatus.BudgetExceeded
                     && hBudget.Result.Points.Count == 0
                     && hInvalid.IsCompleted && hInvalid.Result != null && hInvalid.Result.Status == NavPathStatus.InvalidGrid;
        Check(optOk, "PFSVC 选项：调用方 options 覆盖 / 无 options 用 DefaultOptions（AllowDiagonal=false ⇒ 11 格）/ MaxExpandedNodes 尊重调用方(BudgetExceeded) / null 网格 InvalidGrid",
            $"optPts={hOpt.Result?.Points.Count}/{hOpt.Result?.Cells.Count} defCells={hDef.Result?.Cells.Count} budget={hBudget.Result?.Status} invalid={hInvalid.Result?.Status}");

        // 5.8 DefaultOptions 整体替换（null 归一为非 null）
        var svc8 = new PathfindingService();
        svc8.DefaultOptions = null!;
        var hNullDef = svc8.Request(grid, s, t);
        svc8.Update();
        Check(svc8.DefaultOptions != null && hNullDef.IsCompleted && hNullDef.Result != null && hNullDef.Result.Status == NavPathStatus.Found,
            "PFSVC DefaultOptions 赋 null 归一为新默认选项（不 NRE）", hNullDef.Result?.Status.ToString() ?? "null");
    }

    // ======================================================================
    //  6. Steering 纯函数：Seek/Flee/Arrive/Pursuit/Evade/Separate/Limit
    // ======================================================================
    private static void SectionSteering()
    {
        Console.WriteLine("--- ai: steering ---");

        // Seek
        Vector2 seek = SteeringBehaviors.Seek(Vector2.Zero, new Vector2(3f, 4f), 10f);
        Check(NearV(seek, new Vector2(6f, 8f)) && Near(seek.Length(), 10f)
              && SteeringBehaviors.Seek(new Vector2(5f, 5f), new Vector2(5f, 5f), 10f) == Vector2.Zero
              && SteeringBehaviors.Seek(Vector2.Zero, new Vector2(3f, 4f), 0f) == Vector2.Zero
              && Finite(SteeringBehaviors.Seek(new Vector2(5f, 5f), new Vector2(5f, 5f), 10f)),
            "STEER Seek：方向归一×maxSpeed=(6,8)；重合/速度≤0 ⇒ 零向量（无 NaN）", Fmt(seek));

        // Flee
        Vector2 flee = SteeringBehaviors.Flee(Vector2.Zero, new Vector2(3f, 4f), 10f);
        Vector2 fleePanicIn = SteeringBehaviors.Flee(Vector2.Zero, new Vector2(3f, 4f), 10f, panicRadius: 5f);
        Vector2 fleePanicOut = SteeringBehaviors.Flee(Vector2.Zero, new Vector2(3f, 4f), 10f, panicRadius: 4f);
        Check(NearV(flee, new Vector2(-6f, -8f)) && NearV(fleePanicIn, new Vector2(-6f, -8f))
              && fleePanicOut == Vector2.Zero
              && SteeringBehaviors.Flee(new Vector2(2f, 2f), new Vector2(2f, 2f), 10f) == Vector2.Zero,
            "STEER Flee：背离目标(-6,-8)；panicRadius 内逃离/外零向量（距离==半径仍逃离）；重合零向量",
            $"flee={Fmt(flee)} in={Fmt(fleePanicIn)} out={Fmt(fleePanicOut)}");

        // Arrive
        Vector2 arrFar = SteeringBehaviors.Arrive(Vector2.Zero, new Vector2(200f, 0f), 100f, 50f);
        Vector2 arrHalf = SteeringBehaviors.Arrive(Vector2.Zero, new Vector2(25f, 0f), 100f, 50f);
        Vector2 arrNear = SteeringBehaviors.Arrive(Vector2.Zero, new Vector2(10f, 0f), 100f, 50f);
        Vector2 arrStop = SteeringBehaviors.Arrive(Vector2.Zero, new Vector2(8f, 0f), 100f, 50f, 8f);
        Vector2 arrAt = SteeringBehaviors.Arrive(Vector2.Zero, Vector2.Zero, 100f, 50f);
        Vector2 arrNoSlow = SteeringBehaviors.Arrive(Vector2.Zero, new Vector2(20f, 0f), 100f, 0f);
        bool arriveOk = NearV(arrFar, new Vector2(100f, 0f))
                        && NearV(arrHalf, new Vector2(50f, 0f))
                        && NearV(arrNear, new Vector2(20f, 0f))
                        && arrStop == Vector2.Zero && arrAt == Vector2.Zero && Finite(arrAt)
                        && NearV(arrNoSlow, new Vector2(100f, 0f));
        bool arriveCap = true;
        for (int i = 0; i <= 20; i++)
        {
            Vector2 a = SteeringBehaviors.Arrive(Vector2.Zero, new Vector2(i * 5f, 0f), 100f, 50f, 8f);
            if (a.Length() > 100f + 1e-3f || !Finite(a)) { arriveCap = false; break; }
        }
        Check(arriveOk && arriveCap, "STEER Arrive：slowRadius 外全速 / 内按 dist/slowRadius 线性减速 / stopRadius 内零向量 / 无 slowRadius=Seek / 长度≤maxSpeed",
            $"far={Fmt(arrFar)} half={Fmt(arrHalf)} near={Fmt(arrNear)} stop={Fmt(arrStop)}");

        // Pursuit
        Vector2 targetPos = new Vector2(100f, 0f);
        Vector2 targetVelUp = new Vector2(0f, 10f);
        Vector2 pStill = SteeringBehaviors.Pursuit(Vector2.Zero, new Vector2(10f, 0f), targetPos, Vector2.Zero, 50f);
        Vector2 pNoPred = SteeringBehaviors.Pursuit(Vector2.Zero, Vector2.Zero, targetPos, targetVelUp, 10f, maxPrediction: 0f);
        Vector2 pZeroVel = SteeringBehaviors.Pursuit(Vector2.Zero, Vector2.Zero, targetPos, targetVelUp, 10f, maxPrediction: 2f);
        Vector2 pMovingSelf = SteeringBehaviors.Pursuit(Vector2.Zero, new Vector2(100f, 0f), targetPos, targetVelUp, 10f, maxPrediction: 2f);
        Vector2 pred2 = new Vector2(100f, 20f);
        Vector2 pred1 = new Vector2(100f, 10f);
        bool pursuitOk = NearV(pStill, new Vector2(50f, 0f))
                         && NearV(pNoPred, new Vector2(10f, 0f))
                         && NearV(pZeroVel, SteeringBehaviors.Seek(Vector2.Zero, pred2, 10f))
                         && NearV(pMovingSelf, SteeringBehaviors.Seek(Vector2.Zero, pred1, 10f))
                         && Near(pZeroVel.Length(), 10f)
                         && pZeroVel.Y > 0f && pMovingSelf.Y > 0f
                         && SteeringBehaviors.Pursuit(Vector2.Zero, Vector2.Zero, targetPos, targetVelUp, 0f) == Vector2.Zero;
        Vector2 pDown = SteeringBehaviors.Pursuit(Vector2.Zero, Vector2.Zero, targetPos, new Vector2(0f, -20f), 10f, 2f);
        Check(pursuitOk && pDown.Y < 0f,
            "STEER Pursuit：静止目标=Seek；maxPrediction=0 不预测；自身静止取 maxPrediction；自身速度=dist/speed；目标向上/向下预测方向正确",
            $"zeroVel={Fmt(pZeroVel)} moveSelf={Fmt(pMovingSelf)} down={Fmt(pDown)}");

        // Evade
        Vector2 eStill = SteeringBehaviors.Evade(Vector2.Zero, Vector2.Zero, new Vector2(100f, 0f), Vector2.Zero, 10f);
        Vector2 eFar = SteeringBehaviors.Evade(Vector2.Zero, Vector2.Zero, new Vector2(100f, 0f), Vector2.Zero, 10f, panicRadius: 50f);
        Vector2 eNear = SteeringBehaviors.Evade(Vector2.Zero, Vector2.Zero, new Vector2(30f, 0f), Vector2.Zero, 10f, panicRadius: 50f);
        Vector2 eNoPred = SteeringBehaviors.Evade(Vector2.Zero, Vector2.Zero, new Vector2(100f, 0f), new Vector2(0f, 20f), 10f, 0f, maxPrediction: 0f);
        Vector2 ePred = SteeringBehaviors.Evade(Vector2.Zero, Vector2.Zero, new Vector2(100f, 0f), new Vector2(0f, 20f), 10f, 0f, maxPrediction: 2f);
        Vector2 ePanicCurrent = SteeringBehaviors.Evade(Vector2.Zero, Vector2.Zero, new Vector2(100f, 0f), new Vector2(-50f, 0f), 10f, panicRadius: 50f);
        bool evadeOk = NearV(eStill, new Vector2(-10f, 0f)) && eFar == Vector2.Zero
                       && NearV(eNear, new Vector2(-10f, 0f)) && NearV(eNoPred, new Vector2(-10f, 0f))
                       && ePanicCurrent == Vector2.Zero
                       && ePred.X < 0f && ePred.Y < 0f && Near(ePred.Length(), 10f)
                       && NearV(ePred, SteeringBehaviors.Flee(Vector2.Zero, new Vector2(100f, 40f), 10f));
        Check(evadeOk, "STEER Evade：静止目标=远离(-10,0)；panicRadius 外零向量；预测点远离（目标向上 ⇒ 结果 X<0,Y<0）；panic 按当前距离",
            $"still={Fmt(eStill)} pred={Fmt(ePred)} panic={Fmt(ePanicCurrent)}");

        // Separate
        var sepOne = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { new Vector2(10f, 0f) }, 20f, 100f);
        var sepBottom = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { new Vector2(0f, 5f) }, 20f, 100f);
        var sepFar = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { new Vector2(30f, 0f) }, 20f, 100f);
        var sepSame = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { Vector2.Zero }, 20f, 100f);
        var sepEmpty = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2>(), 20f, 100f);
        var sepNull = SteeringBehaviors.Separate(Vector2.Zero, null!, 20f, 100f);
        var sepSym = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { new Vector2(10f, 0f), new Vector2(-10f, 0f) }, 20f, 100f);
        var sepBothRight = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { new Vector2(5f, 0f), new Vector2(8f, 0f) }, 20f, 100f);
        var sepMix = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { new Vector2(2f, 0f), new Vector2(0f, 10f) }, 20f, 100f);
        var sepIgnoreFar = SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { new Vector2(5f, 0f), new Vector2(50f, 0f), new Vector2(0f, 5f) }, 20f, 100f);
        bool sepOk = NearV(sepOne, new Vector2(-100f, 0f))
                     && NearV(sepBottom, new Vector2(0f, -100f))
                     && sepFar == Vector2.Zero && sepSame == Vector2.Zero && sepEmpty == Vector2.Zero && sepNull == Vector2.Zero
                     && sepSym.Length() <= 1e-3f
                     && sepBothRight.X < 0f && Near(sepBothRight.Length(), 100f) && MathF.Abs(sepBothRight.Y) < 1e-3f
                     && sepMix.X < 0f && sepMix.Y < 0f && MathF.Abs(sepMix.X) > MathF.Abs(sepMix.Y)
                     && Near(sepIgnoreFar.Length(), 100f) && sepIgnoreFar.X < 0f && sepIgnoreFar.Y < 0f
                     && Near(sepIgnoreFar.X, sepIgnoreFar.Y, 0.01f)
                     && SteeringBehaviors.Separate(Vector2.Zero, new List<Vector2> { new Vector2(10f, 0f) }, 0f, 100f) == Vector2.Zero;
        Check(sepOk, "STEER Separate：近邻背离×maxSpeed、远邻/重合/空列表/零参数⇒零；对称抵消；多邻居加权合成并限长",
            $"one={Fmt(sepOne)} mix={Fmt(sepMix)} ignoreFar={Fmt(sepIgnoreFar)} sym={sepSym.Length():0.###}");

        // Limit
        Vector2 limIn = SteeringBehaviors.Limit(new Vector2(3f, 4f), 10f);
        Vector2 limOut = SteeringBehaviors.Limit(new Vector2(3f, 4f), 2f);
        Vector2 limZero = SteeringBehaviors.Limit(new Vector2(3f, 4f), 0f);
        Vector2 limNeg = SteeringBehaviors.Limit(new Vector2(3f, 4f), -5f);
        Vector2 limVecZero = SteeringBehaviors.Limit(Vector2.Zero, 5f);
        bool limitOk = NearV(limIn, new Vector2(3f, 4f)) && NearV(limOut, new Vector2(1.2f, 1.6f))
                       && limZero == Vector2.Zero && limNeg == Vector2.Zero && limVecZero == Vector2.Zero
                       && Near(limOut.Length(), 2f);
        bool limitCap = true;
        for (int i = 0; i < 10; i++)
        {
            Vector2 v = new Vector2(i - 4, i * 2 - 7);
            Vector2 l = SteeringBehaviors.Limit(v, 3.5f);
            if (l.Length() > 3.5f + 1e-3f || !Finite(l)) { limitCap = false; break; }
            if (v.Length() <= 3.5f && l != v) { limitCap = false; break; }
        }
        Check(limitOk && limitCap, "STEER Limit：未超限原样；超限按比例缩至 maxLength；0/负长度⇒零", $"out={Fmt(limOut)}");

        // 确定性：重复调用逐位一致；不修改输入
        Vector2 detIn = new Vector2(2f, 3f);
        Vector2 detTarget = new Vector2(12f, 9f);
        bool det = SteeringBehaviors.Seek(detIn, detTarget, 7f) == SteeringBehaviors.Seek(detIn, detTarget, 7f)
                   && SteeringBehaviors.Arrive(detIn, detTarget, 7f, 20f, 1f) == SteeringBehaviors.Arrive(detIn, detTarget, 7f, 20f, 1f)
                   && SteeringBehaviors.Pursuit(detIn, new Vector2(1f, 2f), detTarget, new Vector2(3f, -1f), 9f) == SteeringBehaviors.Pursuit(detIn, new Vector2(1f, 2f), detTarget, new Vector2(3f, -1f), 9f)
                   && detIn == new Vector2(2f, 3f) && detTarget == new Vector2(12f, 9f);
        Check(det, "STEER 确定性：相同输入重复调用逐位一致、不修改输入", "-");
    }

    // ======================================================================
    //  7. ChaseAgent：无网格/有网格绕墙/重寻路/切换/NoPath/Partial/卡住/Reset/确定性
    // ======================================================================
    private static ChaseSettings WallChaseSettings() => new()
    {
        MaxSpeed = 120f,
        Acceleration = 600f,
        StopDistance = 8f,
        ArriveSlowRadius = 48f,
        RepathInterval = 0.35f,
        DirectChaseRange = 160f,
        TargetMoveTolerance = 24f,
        RequireLineOfSightForDirect = true,
        UseDirectChase = true,
        StuckRecoverySeconds = 0.6f,
    };

    private static void SectionChaseAgent()
    {
        Console.WriteLine("--- ai: chase agent ---");

        // 7.1 ChaseSettings 默认值 + Clone
        var set = new ChaseSettings();
        bool defaults = Near(set.MaxSpeed, 120f) && Near(set.Acceleration, 600f) && Near(set.StopDistance, 8f)
                        && Near(set.ArriveSlowRadius, 48f) && Near(set.RepathInterval, 0.35f)
                        && Near(set.DirectChaseRange, 160f) && Near(set.TargetMoveTolerance, 24f)
                        && set.RequireLineOfSightForDirect && set.UseDirectChase && Near(set.StuckRecoverySeconds, 0.6f);
        var cl = set.Clone();
        bool cloneBefore = !ReferenceEquals(cl, set) && Near(cl.MaxSpeed, 120f) && Near(cl.Acceleration, 600f)
                           && Near(cl.StopDistance, 8f) && Near(cl.ArriveSlowRadius, 48f) && Near(cl.RepathInterval, 0.35f)
                           && Near(cl.DirectChaseRange, 160f) && Near(cl.TargetMoveTolerance, 24f)
                           && cl.RequireLineOfSightForDirect && cl.UseDirectChase && Near(cl.StuckRecoverySeconds, 0.6f);
        cl.MaxSpeed = 1f; cl.Acceleration = 2f; cl.StopDistance = 3f; cl.ArriveSlowRadius = 4f; cl.RepathInterval = 5f;
        cl.DirectChaseRange = 6f; cl.TargetMoveTolerance = 7f; cl.RequireLineOfSightForDirect = false; cl.UseDirectChase = false;
        cl.StuckRecoverySeconds = 8f;
        bool cloneIndep = Near(set.MaxSpeed, 120f) && Near(set.Acceleration, 600f) && Near(set.StopDistance, 8f)
                          && Near(set.ArriveSlowRadius, 48f) && Near(set.RepathInterval, 0.35f) && Near(set.DirectChaseRange, 160f)
                          && Near(set.TargetMoveTolerance, 24f) && set.RequireLineOfSightForDirect && set.UseDirectChase
                          && Near(set.StuckRecoverySeconds, 0.6f)
                          && Near(cl.MaxSpeed, 1f) && Near(cl.StuckRecoverySeconds, 8f) && !cl.UseDirectChase;
        Check(defaults && cloneBefore && cloneIndep,
            "CHASE ChaseSettings 默认值（10 项）+ Clone 独立副本（改副本不影响原对象）",
            $"spd={set.MaxSpeed} acc={set.Acceleration} stop={set.StopDistance} slow={set.ArriveSlowRadius} repath={set.RepathInterval} range={set.DirectChaseRange} tol={set.TargetMoveTolerance} los={set.RequireLineOfSightForDirect} direct={set.UseDirectChase} stuck={set.StuckRecoverySeconds}");

        // 7.2 构造默认值
        var fresh = new ChaseAgent();
        var holder = new ChaseSettings();
        var held = new ChaseAgent(new Vector2(5f, 6f), holder);
        bool freshOk = fresh.Position == Vector2.Zero && fresh.Velocity == Vector2.Zero && fresh.Settings != null
                       && fresh.CurrentPath == null && fresh.Mode == ChaseMode.Idle && fresh.RepathCount == 0
                       && fresh.LastKnownTargetPosition == Vector2.Zero && fresh.CurrentWaypointIndex == 0
                       && held.Position == new Vector2(5f, 6f) && ReferenceEquals(held.Settings, holder)
                       && new ChaseAgent(default, null!).Settings != null;
        Check(freshOk, "CHASE 构造默认：位置/速度/Idle/无路径/RepathCount=0；Settings 传入实例直接持有、null 回退默认",
            $"mode={fresh.Mode} pos={Fmt(fresh.Position)}");

        // 7.3 无网格：直接追击 → 到达并停
        var directCfg = new ChaseSettings { MaxSpeed = 100f, Acceleration = 1000f, StopDistance = 8f, ArriveSlowRadius = 48f };
        var dAgent = new ChaseAgent(new Vector2(0f, 0f), directCfg);
        Vector2 dTarget = new Vector2(200f, 0f);
        bool sawDirect = false;
        ChaseStep dStep = default;
        int dSteps = 0;
        for (; dSteps < 600; dSteps++)
        {
            dStep = dAgent.Update(Dt, dTarget, Vector2.Zero, null);
            if (dStep.Mode == ChaseMode.Direct) sawDirect = true;
            if (dStep.Mode == ChaseMode.Arrived) break;
        }
        Vector2 posAtArrive = dAgent.Position;
        ChaseStep dAfter = default;
        for (int i = 0; i < 20; i++) dAfter = dAgent.Update(Dt, dTarget, Vector2.Zero, null);
        bool directOk = dSteps < 600 && dStep.Mode == ChaseMode.Arrived && sawDirect
                        && dAgent.Mode == ChaseMode.Arrived && dStep.DistanceToTarget <= 8f + 1e-3f
                        && dAgent.Velocity == Vector2.Zero && dStep.Velocity == Vector2.Zero
                        && dStep.Path == null && dStep.PathStatus == null && !dStep.Repathed
                        && dAgent.RepathCount == 0 && dAgent.CurrentPath == null && dAgent.CurrentWaypointIndex == 0
                        && dStep.HasLineOfSight && dAgent.LastKnownTargetPosition == dTarget
                        && dAgent.Position.X > 190f && MathF.Abs(dAgent.Position.Y) < 1f
                        && dAfter.Mode == ChaseMode.Arrived && dAgent.Position == posAtArrive && dAgent.Velocity == Vector2.Zero;
        Check(directOk, "CHASE 无网格：始终 Direct 逼近 → 到点 Arrived（dist≤StopDistance、速度清零、路径清空）→ 后续帧保持静止",
            $"steps={dSteps} arrivePos={Fmt(posAtArrive)} dist={dStep.DistanceToTarget:0.###} repath={dAgent.RepathCount}");

        // 7.4 dt<=0：只决策不移动
        var zAgent = new ChaseAgent(new Vector2(10f, 20f), new ChaseSettings { MaxSpeed = 100f, Acceleration = 1000f, StopDistance = 8f });
        ChaseStep z0 = zAgent.Update(0f, new Vector2(110f, 20f), Vector2.Zero, null);
        ChaseStep zNeg = zAgent.Update(-0.5f, new Vector2(110f, 20f), Vector2.Zero, null);
        var zAt = new ChaseAgent(Vector2.Zero, new ChaseSettings { StopDistance = 8f });
        ChaseStep zArrived = zAt.Update(0f, Vector2.Zero, Vector2.Zero, null);
        bool dtOk = z0.Mode == ChaseMode.Direct && zNeg.Mode == ChaseMode.Direct
                    && zAgent.Position == new Vector2(10f, 20f) && zAgent.Velocity == Vector2.Zero
                    && zNeg.Position == new Vector2(10f, 20f) && zNeg.Velocity == Vector2.Zero
                    && zArrived.Mode == ChaseMode.Arrived && zAt.Velocity == Vector2.Zero && zAt.Position == Vector2.Zero;
        Check(dtOk, "CHASE deltaTime<=0：只决策不移动（位置不变）；已在停止距离内仍进入 Arrived 并清零速度",
            $"dt0={z0.Mode} neg={zNeg.Mode} arrived={zArrived.Mode}");

        // 7.5 有网格直接追击（距离内+视线通）→ 到达
        var openGrid = MakeGrid(20, 10);
        Vector2 oStart = openGrid.CellCenter(1, 1);
        Vector2 oNear = openGrid.CellCenter(3, 1);
        var oAgent = new ChaseAgent(oStart, WallChaseSettings());
        ChaseStep oStep = oAgent.Update(Dt, oNear, Vector2.Zero, openGrid);
        bool oDirect = oStep.Mode == ChaseMode.Direct && oAgent.CurrentPath == null && oAgent.RepathCount == 0
                       && !oStep.Repathed && oStep.Path == null && oStep.PathStatus == null
                       && oStep.HasLineOfSight && oStep.Position.X > oStart.X;
        ChaseStep oArrive = default;
        int oSteps = 0;
        for (; oSteps < 300; oSteps++)
        {
            oArrive = oAgent.Update(Dt, oNear, Vector2.Zero, openGrid);
            if (oArrive.Mode == ChaseMode.Arrived) break;
        }
        Check(oDirect && oSteps < 300 && oArrive.Mode == ChaseMode.Arrived && oArrive.DistanceToTarget <= 8f + 1e-3f
              && oAgent.Velocity == Vector2.Zero && oAgent.RepathCount == 0,
            "CHASE 有网格直接追击：近距+视线通 ⇒ Direct（不寻路、RepathCount=0）→ 到达 Arrived",
            $"first={oStep.Mode} steps={oSteps} dist={oArrive.DistanceToTarget:0.###}");

        // 7.6 有网格绕墙：PathFollowing → 绕缺口 → Arrived；不进入阻挡格；不穿墙
        var wall = MakeGrid(15, 10);
        for (int y = 0; y <= 5; y++) wall.SetBlocked(7, y, true);
        Vector2 wStart = wall.CellCenter(1, 4);
        Vector2 wGoal = wall.CellCenter(13, 4);
        var wAgent = new ChaseAgent(wStart, WallChaseSettings());
        bool sawPathFollowing = false, sawFoundPath = false, enteredBlocked = false, sawWaypointAdvance = false, hadPathStatus = false;
        float maxY = wStart.Y;
        int wSteps = 0;
        ChaseStep wStep = default;
        for (; wSteps < 60 * 30; wSteps++)
        {
            wStep = wAgent.Update(Dt, wGoal, Vector2.Zero, wall);
            if (wStep.Mode == ChaseMode.PathFollowing)
            {
                sawPathFollowing = true;
                if (wAgent.CurrentPath != null && wAgent.CurrentPath.Status == NavPathStatus.Found)
                {
                    sawFoundPath = true;
                    if (wAgent.CurrentPath.Points.Count > 1 && wAgent.CurrentWaypointIndex >= 1 && wAgent.CurrentWaypointIndex < wAgent.CurrentPath.Points.Count)
                        sawWaypointAdvance = true;
                }
                if (wStep.PathStatus == NavPathStatus.Found) hadPathStatus = true;
            }
            if (wAgent.Position.Y > maxY) maxY = wAgent.Position.Y;
            if (!wall.IsWalkableWorld(wAgent.Position)) enteredBlocked = true;
            if (wStep.Mode == ChaseMode.Arrived) break;
        }
        bool wallOk = wSteps < 60 * 30 && wStep.Mode == ChaseMode.Arrived && sawPathFollowing && sawFoundPath
                      && hadPathStatus && sawWaypointAdvance && !enteredBlocked
                      && maxY > 5f * 32f + 16f
                      && wAgent.RepathCount >= 1 && wAgent.CurrentPath == null
                      && wAgent.Velocity == Vector2.Zero && wStep.DistanceToTarget <= 8f + 1e-3f
                      && wAgent.LastKnownTargetPosition == wGoal;
        Check(wallOk, "CHASE 有网格绕墙：PathFollowing 沿 A* 路径绕缺口（maxY 进入缺口行）→ Arrived；全程不进入阻挡格；路径/路点下标推进；RepathCount≥1",
            $"steps={wSteps} maxY={maxY:0.#} blocked={enteredBlocked} repath={wAgent.RepathCount} dist={wStep.DistanceToTarget:0.###}");

        // 7.7 重寻路触发：目标移动超容差 / 未超容差 / 网格 Version 变化 / 间隔到 / 间隔<=0
        var wall2 = MakeGrid(15, 10);
        for (int y = 0; y <= 5; y++) wall2.SetBlocked(7, y, true);
        var repCfg = WallChaseSettings();
        repCfg.RepathInterval = 100f;
        var rAgent = new ChaseAgent(wall2.CellCenter(1, 4), repCfg);
        Vector2 rTarget = wall2.CellCenter(13, 4);
        ChaseStep r1 = rAgent.Update(Dt, rTarget, Vector2.Zero, wall2);
        bool rFirst = r1.Mode == ChaseMode.PathFollowing && r1.Repathed && rAgent.RepathCount == 1
                      && r1.PathStatus == NavPathStatus.Found && rAgent.CurrentPath != null
                      && rAgent.CurrentPath.GridVersion == wall2.Version && r1.Path != null;
        ChaseStep r2 = rAgent.Update(Dt, rTarget, Vector2.Zero, wall2);
        bool rNoRepath = !r2.Repathed && rAgent.RepathCount == 1 && r2.Mode == ChaseMode.PathFollowing;
        Vector2 rTargetMoved = rTarget + new Vector2(0f, 40f);
        ChaseStep r3 = rAgent.Update(Dt, rTargetMoved, Vector2.Zero, wall2);
        bool rMovedRepath = r3.Repathed && rAgent.RepathCount == 2;
        Vector2 rTargetSmall = rTargetMoved + new Vector2(0f, 10f);
        ChaseStep r4 = rAgent.Update(Dt, rTargetSmall, Vector2.Zero, wall2);
        bool rSmallNoRepath = !r4.Repathed && rAgent.RepathCount == 2;
        wall2.SetBlocked(6, 8, true);
        ChaseStep r5 = rAgent.Update(Dt, rTargetSmall, Vector2.Zero, wall2);
        bool rGridRepath = r5.Repathed && rAgent.RepathCount == 3 && r5.Mode == ChaseMode.PathFollowing
                           && rAgent.CurrentPath != null && rAgent.CurrentPath.GridVersion == wall2.Version
                           && r5.PathStatus == NavPathStatus.Found;
        Check(rFirst && rNoRepath && rMovedRepath && rSmallNoRepath && rGridRepath,
            "CHASE 重寻路触发：首次(1) → 静止不重算 → 目标移动>容差(+1) → 小移动≤容差(不增) → 网格 Version 变化(+1) 且新路径 GridVersion 同步",
            $"count={rAgent.RepathCount} first={rFirst} no={rNoRepath} moved={rMovedRepath} small={rSmallNoRepath} grid={rGridRepath}");

        // 间隔到：RepathInterval=0.1，前 0.09s 不重算，累计≥0.1s 重算
        var intCfg = WallChaseSettings();
        intCfg.RepathInterval = 0.1f;
        var iAgent = new ChaseAgent(wall.CellCenter(1, 4), intCfg);
        Vector2 iTarget = wall.CellCenter(13, 4);
        ChaseStep i0 = iAgent.Update(0.03f, iTarget, Vector2.Zero, wall);
        ChaseStep i1 = iAgent.Update(0.03f, iTarget, Vector2.Zero, wall);
        ChaseStep i2 = iAgent.Update(0.03f, iTarget, Vector2.Zero, wall);
        int after009 = iAgent.RepathCount;
        ChaseStep i3 = iAgent.Update(0.03f, iTarget, Vector2.Zero, wall);
        int after012 = iAgent.RepathCount;
        var zeroIntCfg = WallChaseSettings();
        zeroIntCfg.RepathInterval = 0f;
        var ziAgent = new ChaseAgent(wall.CellCenter(1, 4), zeroIntCfg);
        for (int i = 0; i < 3; i++) ziAgent.Update(Dt, iTarget, Vector2.Zero, wall);
        Check(i0.Repathed && after009 == 1 && !i2.Repathed && i3.Repathed && after012 == 2
              && ziAgent.RepathCount == 3,
            "CHASE 重寻路间隔：RepathInterval=0.1 ⇒ 累计 0.09s 不重算、0.12s 触发第 2 次；RepathInterval=0 ⇒ 每帧重算（3 帧=3 次）",
            $"after009={after009} after012={after012} zeroInt={ziAgent.RepathCount}");

        // 7.8 直接 ↔ 寻路跟随自动切换
        var swAgent = new ChaseAgent(openGrid.CellCenter(1, 1), WallChaseSettings());
        Vector2 swNear = openGrid.CellCenter(3, 1);
        Vector2 swFar = openGrid.CellCenter(13, 1);
        ChaseStep sw1 = swAgent.Update(Dt, swNear, Vector2.Zero, openGrid);
        int swRepathAfter1 = swAgent.RepathCount;
        ChaseStep sw2 = swAgent.Update(Dt, swFar, Vector2.Zero, openGrid);
        int swRepathAfter2 = swAgent.RepathCount;
        bool swPathAfter2 = swAgent.CurrentPath != null && swAgent.CurrentPath.Status == NavPathStatus.Found;
        ChaseStep sw3 = swAgent.Update(Dt, swFar, Vector2.Zero, openGrid);
        ChaseStep sw4 = swAgent.Update(Dt, swNear, Vector2.Zero, openGrid);
        bool switchOk = sw1.Mode == ChaseMode.Direct && swRepathAfter1 == 0
                        && sw2.Mode == ChaseMode.PathFollowing && sw2.Repathed && swRepathAfter2 == 1
                        && swPathAfter2
                        && sw3.Mode == ChaseMode.PathFollowing
                        && sw4.Mode == ChaseMode.Direct && swAgent.CurrentPath == null && swAgent.RepathCount == 1;
        Check(switchOk, "CHASE 直接↔寻路切换：近距直达 Direct → 目标拉远(>DirectChaseRange) PathFollowing 并寻路 → 再拉近 Direct 且清路径/不再重算",
            $"modes={sw1.Mode}->{sw2.Mode}->{sw3.Mode}->{sw4.Mode} repath={swRepathAfter1},{swRepathAfter2},{swAgent.RepathCount}");

        // UseDirectChase=false / DirectChaseRange=0 ⇒ 即使近距+视线通也走寻路
        var noDirectCfg = WallChaseSettings();
        noDirectCfg.UseDirectChase = false;
        var ndAgent = new ChaseAgent(openGrid.CellCenter(1, 1), noDirectCfg);
        ChaseStep nd1 = ndAgent.Update(Dt, openGrid.CellCenter(3, 1), Vector2.Zero, openGrid);
        var zeroRangeCfg = WallChaseSettings();
        zeroRangeCfg.DirectChaseRange = 0f;
        var zrAgent = new ChaseAgent(openGrid.CellCenter(1, 1), zeroRangeCfg);
        ChaseStep zr1 = zrAgent.Update(Dt, openGrid.CellCenter(3, 1), Vector2.Zero, openGrid);
        Check(nd1.Mode == ChaseMode.PathFollowing && ndAgent.CurrentPath != null && ndAgent.RepathCount == 1
              && zr1.Mode == ChaseMode.PathFollowing && zrAgent.CurrentPath != null && zrAgent.RepathCount == 1,
            "CHASE UseDirectChase=false 或 DirectChaseRange=0 ⇒ 近距+视线通也走 PathFollowing",
            $"useDirectFalse={nd1.Mode} range0={zr1.Mode}");

        // 视线要求：同距离/同墙，RequireLineOfSightForDirect 决定 Direct 还是 PathFollowing
        var losGrid = MakeGrid(10, 5, 32f);
        for (int y = 0; y <= 3; y++) losGrid.SetBlocked(5, y, true);
        Vector2 lbStart = losGrid.CellCenter(1, 2);
        Vector2 lbTarget = losGrid.CellCenter(7, 2);
        var reqLosCfg = WallChaseSettings();
        reqLosCfg.DirectChaseRange = 300f;
        reqLosCfg.RepathInterval = 100f;
        var reqAgent = new ChaseAgent(lbStart, reqLosCfg);
        ChaseStep reqStep = reqAgent.Update(Dt, lbTarget, Vector2.Zero, losGrid);
        var noReqCfg = WallChaseSettings();
        noReqCfg.DirectChaseRange = 300f;
        noReqCfg.RequireLineOfSightForDirect = false;
        noReqCfg.RepathInterval = 100f;
        var noReqAgent = new ChaseAgent(lbStart, noReqCfg);
        ChaseStep noReqStep = noReqAgent.Update(Dt, lbTarget, Vector2.Zero, losGrid);
        bool losGateOk = reqStep.Mode == ChaseMode.PathFollowing && reqAgent.CurrentPath != null && !reqStep.HasLineOfSight
                         && noReqStep.Mode == ChaseMode.Direct && noReqAgent.CurrentPath == null && noReqAgent.RepathCount == 0
                         && !noReqStep.HasLineOfSight;
        Check(losGateOk, "CHASE 直接追击需视线：目标在 DirectChaseRange 内但被墙挡 ⇒ RequireLOS=true 走 PathFollowing；=false 走 Direct；HasLineOfSight=false 如实上报",
            $"require={reqStep.Mode} noRequire={noReqStep.Mode}");

        // 到点条件也要求视线：薄墙两侧距离 <= StopDistance
        var thin = MakeGrid(10, 5, 32f);
        for (int y = 0; y <= 3; y++) thin.SetBlocked(5, y, true);
        Vector2 thStart = thin.CellCenter(4, 2);
        Vector2 thTarget = thin.CellCenter(6, 2);
        var thReqCfg = WallChaseSettings();
        thReqCfg.StopDistance = 80f;
        thReqCfg.RepathInterval = 100f;
        var thReqAgent = new ChaseAgent(thStart, thReqCfg);
        ChaseStep thReq = thReqAgent.Update(Dt, thTarget, Vector2.Zero, thin);
        var thNoReqCfg = WallChaseSettings();
        thNoReqCfg.StopDistance = 80f;
        thNoReqCfg.RequireLineOfSightForDirect = false;
        var thNoReqAgent = new ChaseAgent(thStart, thNoReqCfg);
        ChaseStep thNoReq = thNoReqAgent.Update(Dt, thTarget, Vector2.Zero, thin);
        Check(thReq.Mode == ChaseMode.PathFollowing && thReqAgent.CurrentPath != null
              && !thReq.HasLineOfSight
              && thNoReq.Mode == ChaseMode.Arrived && thNoReqAgent.Velocity == Vector2.Zero && thNoReq.DistanceToTarget <= 80f,
            "CHASE 到点需视线：距离 64≤StopDistance=80 但视线被墙挡 ⇒ 要求视线时不 Arrived（改走寻路）；不要求视线 ⇒ 立即 Arrived",
            $"require={thReq.Mode} noRequire={thNoReq.Mode}");

        // 7.9 不可达：Partial（默认可跟随）与 NoPath（禁止部分路径）
        var unreachable = MakeGrid(8, 5, 32f);
        for (int y = 0; y < 5; y++) unreachable.SetBlocked(4, y, true);
        Vector2 uStart = unreachable.CellCenter(1, 2);
        Vector2 uTarget = unreachable.CellCenter(6, 2);
        Vector2 uNearestReachable = unreachable.CellCenter(3, 2);
        var uCfg = WallChaseSettings();
        uCfg.DirectChaseRange = 100f;
        uCfg.RepathInterval = 100f;
        var uAgent = new ChaseAgent(uStart, uCfg);
        ChaseStep uFirst = uAgent.Update(Dt, uTarget, Vector2.Zero, unreachable);
        bool partialFirst = uFirst.Mode == ChaseMode.PathFollowing && uFirst.Repathed && uFirst.PathStatus == NavPathStatus.Partial
                            && uAgent.CurrentPath != null && uAgent.CurrentPath.Status == NavPathStatus.Partial
                            && uAgent.RepathCount == 1 && uFirst.Path != null;
        bool uBlocked = false;
        ChaseStep uStep = uFirst;
        int uSteps = 0;
        for (; uSteps < 60 * 8; uSteps++)
        {
            uStep = uAgent.Update(Dt, uTarget, Vector2.Zero, unreachable);
            if (!unreachable.IsWalkableWorld(uAgent.Position)) uBlocked = true;
        }
        float uDistToNearest = Vector2.Distance(uAgent.Position, uNearestReachable);
        float uDistToTarget = Vector2.Distance(uAgent.Position, uTarget);
        bool partialFollow = uStep.Mode == ChaseMode.PathFollowing && uAgent.CurrentPath != null
                             && uAgent.CurrentPath.Status == NavPathStatus.Partial
                             && !uBlocked && uDistToNearest <= 12f
                             && uDistToTarget > 80f && uAgent.Position.X > uStart.X + 40f;
        Check(partialFirst && partialFollow,
            "CHASE 不可达默认 Partial：PathFollowing 跟随部分路径到墙前最近可达点（(112,80) ±12）并停下；不进入阻挡格；距离目标仍 >80",
            $"first={uFirst.Mode}/{uFirst.PathStatus} end={uStep.Mode} pos={Fmt(uAgent.Position)} dNear={uDistToNearest:0.##} dTarget={uDistToTarget:0.##}");

        var npCfg = WallChaseSettings();
        npCfg.DirectChaseRange = 100f;
        npCfg.RepathInterval = 100f;
        var npAgent = new ChaseAgent(uStart, npCfg);
        var noPartialOpts = new PathfindingOptions { AllowPartialPath = false };
        ChaseStep np1 = npAgent.Update(Dt, uTarget, Vector2.Zero, unreachable, noPartialOpts);
        ChaseStep np2 = npAgent.Update(Dt, uTarget, Vector2.Zero, unreachable, noPartialOpts);
        ChaseStep np3 = npAgent.Update(Dt, uTarget, Vector2.Zero, unreachable, noPartialOpts);
        bool noPathOk = np1.Mode == ChaseMode.NoPath && np1.Repathed && np1.PathStatus == NavPathStatus.NoPath
                        && np1.Path != null && npAgent.CurrentPath == null && npAgent.Velocity == Vector2.Zero
                        && np1.Position == uStart && npAgent.RepathCount == 1
                        && np2.Mode == ChaseMode.NoPath && !np2.Repathed && np2.Velocity == Vector2.Zero
                        && npAgent.Position == uStart && npAgent.RepathCount == 1
                        && np3.Mode == ChaseMode.NoPath && npAgent.Position == uStart
                        && npAgent.LastKnownTargetPosition == uTarget;
        Check(noPathOk, "CHASE NoPath：AllowPartialPath=false 且不可达 ⇒ NoPath（速度清零、原地不动、CurrentPath=null、失败 Path/PathStatus 上报）；稳态不再重算",
            $"mode={np1.Mode}/{np2.Mode} repath={npAgent.RepathCount} pos={Fmt(npAgent.Position)}");

        // NoPath 后换到可达网格/新目标 ⇒ 恢复寻路并到达
        var rcAgent = new ChaseAgent(wall.CellCenter(1, 4), WallChaseSettings());
        Vector2 rcStartTarget = wall.CellCenter(13, 4);
        rcAgent.Update(Dt, uTarget, Vector2.Zero, unreachable, noPartialOpts);
        rcAgent.Update(Dt, uTarget, Vector2.Zero, unreachable, noPartialOpts);
        ChaseStep rcStep = default;
        bool rcRecovered = false;
        for (int i = 0; i < 60 * 20; i++)
        {
            rcStep = rcAgent.Update(Dt, rcStartTarget, Vector2.Zero, wall);
            if (rcStep.Mode == ChaseMode.PathFollowing || rcStep.Mode == ChaseMode.Arrived) { rcRecovered = true; break; }
        }
        Check(rcRecovered && rcAgent.RepathCount >= 2,
            "CHASE NoPath 后换到可达网格/新目标 ⇒ 恢复寻路（网格引用变化触发重算）",
            $"mode={rcStep.Mode} repath={rcAgent.RepathCount}");

        // 7.10 卡住恢复：低速导致 0.6s 位移 < max(2, MaxSpeed*0.1*StuckRecoverySeconds) ⇒ 强制重寻路
        var stuckCfg = WallChaseSettings();
        stuckCfg.MaxSpeed = 1f;
        stuckCfg.Acceleration = 600f;
        stuckCfg.RepathInterval = 100f;
        var stuckAgent = new ChaseAgent(wall.CellCenter(1, 4), stuckCfg);
        stuckAgent.Update(Dt, wGoal, Vector2.Zero, wall);
        for (int i = 0; i < 120; i++) stuckAgent.Update(Dt, wGoal, Vector2.Zero, wall);
        bool stuckOk = stuckAgent.RepathCount >= 2 && stuckAgent.Position.X - wall.CellCenter(1, 4).X < 5f;
        var ctrlCfg = WallChaseSettings();
        ctrlCfg.RepathInterval = 100f;
        var ctrlAgent = new ChaseAgent(wall.CellCenter(1, 4), ctrlCfg);
        ctrlAgent.Update(Dt, wGoal, Vector2.Zero, wall);
        for (int i = 0; i < 42; i++) ctrlAgent.Update(Dt, wGoal, Vector2.Zero, wall);
        bool stuckCtrl = ctrlAgent.RepathCount == 1 && ctrlAgent.Position.X - wall.CellCenter(1, 4).X > 10f;
        Check(stuckOk && stuckCtrl,
            "CHASE 卡住恢复：MaxSpeed=1 时 0.6s 位移<2 ⇒ 强制重寻路（2s 内 RepathCount≥2）；正常速度 0.7s 位移>2 ⇒ 不触发（保持 1 次）",
            $"stuckRepath={stuckAgent.RepathCount} dx={stuckAgent.Position.X - wall.CellCenter(1, 4).X:0.##} ctrlRepath={ctrlAgent.RepathCount} ctrlDx={ctrlAgent.Position.X - wall.CellCenter(1, 4).X:0.##}");

        // 7.11 Reset：清速度/路径/计时/计数；保留 Settings；重置后可再次到达
        var resetAgent = new ChaseAgent(wall.CellCenter(1, 4), WallChaseSettings());
        for (int i = 0; i < 20; i++) resetAgent.Update(Dt, wGoal, Vector2.Zero, wall);
        bool dirty = resetAgent.RepathCount >= 1 && resetAgent.CurrentPath != null && resetAgent.Position != wall.CellCenter(1, 4);
        var settingsRef = resetAgent.Settings;
        resetAgent.Reset(new Vector2(7f, 8f));
        bool resetOk = dirty && resetAgent.Position == new Vector2(7f, 8f) && resetAgent.Velocity == Vector2.Zero
                       && resetAgent.Mode == ChaseMode.Idle && resetAgent.CurrentPath == null && resetAgent.RepathCount == 0
                       && resetAgent.CurrentWaypointIndex == 0 && resetAgent.LastKnownTargetPosition == new Vector2(7f, 8f)
                       && ReferenceEquals(resetAgent.Settings, settingsRef);
        ChaseStep re1 = resetAgent.Update(Dt, new Vector2(9f, 8f), Vector2.Zero, null);
        bool reusable = re1.Mode == ChaseMode.Direct || re1.Mode == ChaseMode.Arrived;
        Check(resetOk && reusable, "CHASE Reset：位置=新位置、速度零、Idle、路径清空、RepathCount=0、路点下标=0、Settings 保留；重置后可再次运行",
            $"pos={Fmt(resetAgent.Position)} mode={resetAgent.Mode} repath={resetAgent.RepathCount} after={re1.Mode}");

        // 7.12 确定性：同配置/同目标序列 ⇒ 逐步位置/模式/RepathCount 完全一致
        var detGrid = MakeGrid(20, 10);
        var detCfgA = WallChaseSettings();
        var detCfgB = WallChaseSettings();
        var detA = new ChaseAgent(detGrid.CellCenter(1, 1), detCfgA);
        var detB = new ChaseAgent(detGrid.CellCenter(1, 1), detCfgB);
        Vector2 detTargetStart = detGrid.CellCenter(12, 5);
        Vector2 detTargetVel = new Vector2(40f, 0f);
        bool det = true;
        string detDetail = "-";
        for (int i = 0; i < 180; i++)
        {
            Vector2 tp = detTargetStart + detTargetVel * (i * Dt);
            ChaseStep sa = detA.Update(Dt, tp, detTargetVel, detGrid);
            ChaseStep sb = detB.Update(Dt, tp, detTargetVel, detGrid);
            if (sa.Mode != sb.Mode || sa.Position != sb.Position || sa.Velocity != sb.Velocity
                || sa.DistanceToTarget != sb.DistanceToTarget || sa.Repathed != sb.Repathed
                || detA.RepathCount != detB.RepathCount)
            {
                det = false;
                detDetail = $"frame {i}: {sa.Mode}/{sb.Mode} {Fmt(sa.Position)} vs {Fmt(sb.Position)}";
                break;
            }
        }
        Check(det && detA.Mode != ChaseMode.Idle, "CHASE 确定性：两实例同配置/同移动目标序列 180 帧 ⇒ 每帧 Mode/Position/Velocity/Repath 完全一致",
            detDetail + $" mode={detA.Mode} repath={detA.RepathCount}");

        // 7.13 Step 字段一致性 + 到点清路径/路点
        var fieldAgent = new ChaseAgent(wall.CellCenter(1, 4), WallChaseSettings());
        ChaseStep fs = fieldAgent.Update(Dt, wGoal, Vector2.Zero, wall);
        bool fieldsOk = fs.Position == fieldAgent.Position && fs.Velocity == fieldAgent.Velocity
                        && fs.Mode == fieldAgent.Mode && fs.TargetPosition == wGoal
                        && Near(fs.DistanceToTarget, Vector2.Distance(fieldAgent.Position, wGoal))
                        && fs.PathStatus == fieldAgent.CurrentPath?.Status
                        && fieldAgent.LastKnownTargetPosition == wGoal;
        Check(fieldsOk, "CHASE ChaseStep 字段：Position/Velocity/Mode/TargetPosition/DistanceToTarget 与 Agent 一致；LastKnownTargetPosition 更新",
            $"mode={fs.Mode} d={fs.DistanceToTarget:0.##}");
    }

    // ======================================================================
    //  8. 感知：PerceptionMath + AIPerceptionComponent
    // ======================================================================
    private static void SectionPerception()
    {
        Console.WriteLine("--- ai: perception ---");

        // 8.1 PerceptionMath.InCone：视锥总角 / 朝向 / 距离 / 零朝向 / 全向 / 退化
        Vector2 o = Vector2.Zero;
        Vector2 faceX = new Vector2(1f, 0f);
        bool coneBasics = PerceptionMath.InCone(o, faceX, new Vector2(10f, 0f), 100f, 90f)
                          && !PerceptionMath.InCone(o, faceX, new Vector2(-10f, 0f), 100f, 90f)
                          && PerceptionMath.InCone(o, faceX, new Vector2(10f, 10f), 100f, 90f)
                          && !PerceptionMath.InCone(o, faceX, new Vector2(10f, 11f), 100f, 90f)
                          && !PerceptionMath.InCone(o, faceX, new Vector2(5f, 8.67f), 100f, 90f)
                          && PerceptionMath.InCone(o, faceX, new Vector2(10f, 8.39f), 100f, 90f);
        Check(coneBasics, "PERC InCone：90°=总视锥角（±45°）；45° 边界可见、>45° 不可见（60° 不可见）",
            "boundary=45deg");

        bool coneZeroFacing = PerceptionMath.InCone(o, Vector2.Zero, new Vector2(10f, 0f), 100f, 90f)
                              && !PerceptionMath.InCone(o, Vector2.Zero, new Vector2(-10f, 0f), 100f, 90f)
                              && PerceptionMath.InCone(o, Vector2.Zero, new Vector2(0f, 10f), 100f, 181f);
        Check(coneZeroFacing, "PERC InCone：facing 为零向量按 +X 处理（+X 可见、-X 不可见）", "-");

        bool coneRange = PerceptionMath.InCone(o, faceX, new Vector2(100f, 0f), 100f, 90f)
                         && !PerceptionMath.InCone(o, faceX, new Vector2(101f, 0f), 100f, 90f)
                         && !PerceptionMath.InCone(o, faceX, new Vector2(0f, 0f), 0f, 90f)
                         && !PerceptionMath.InCone(o, faceX, new Vector2(10f, 0f), 0f, 360f)
                         && !PerceptionMath.InCone(o, faceX, new Vector2(10f, 0f), -5f, 90f);
        Check(coneRange, "PERC InCone：距离=range 可见、超出不可见；range<=0 恒 false（即使同点/全向）", "-");

        bool coneSame = PerceptionMath.InCone(o, new Vector2(-1f, 0f), o, 100f, 90f)
                        && PerceptionMath.InCone(o, new Vector2(-1f, 0f), o, 100f, 10f);
        Check(coneSame, "PERC InCone：目标与观察者同点（range>0）视为可见（忽略朝向/角度）", "-");

        bool coneWide = PerceptionMath.InCone(o, faceX, new Vector2(-10f, 0f), 100f, 360f)
                        && PerceptionMath.InCone(o, faceX, new Vector2(-10f, 0f), 100f, 720f)
                        && PerceptionMath.InCone(o, faceX, new Vector2(0f, 10f), 100f, 180f)
                        && !PerceptionMath.InCone(o, faceX, new Vector2(-1f, 1f), 100f, 180f)
                        && !PerceptionMath.InCone(o, faceX, new Vector2(10f, 0f), 100f, -10f)
                        && PerceptionMath.InCone(o, new Vector2(100f, 0f), new Vector2(10f, 10f), 100f, 90f);
        Check(coneWide, "PERC InCone：angle>=360 全向；180°=±90° 边界；负角度无视野；facing 无需预先归一化", "-");

        // 8.2 CanSee：视线委托 + 调用时机
        int losCalls = 0;
        Func<Vector2, Vector2, bool> alwaysBlocked = (_, _) => { losCalls++; return false; };
        Func<Vector2, Vector2, bool> alwaysClear = (_, _) => { losCalls++; return true; };
        bool seeInCone = PerceptionMath.CanSee(o, faceX, new Vector2(50f, 0f), 100f, 90f, alwaysClear);
        int callsAfterInCone = losCalls;
        bool seeBlocked = PerceptionMath.CanSee(o, faceX, new Vector2(50f, 0f), 100f, 90f, alwaysBlocked);
        int callsAfterBlocked = losCalls;
        bool seeOutOfCone = PerceptionMath.CanSee(o, faceX, new Vector2(-50f, 0f), 100f, 90f, alwaysBlocked);
        int callsAfterOut = losCalls;
        bool seeSame = PerceptionMath.CanSee(o, faceX, o, 100f, 90f, alwaysBlocked);
        int callsAfterSame = losCalls;
        bool seeNoDelegate = PerceptionMath.CanSee(o, faceX, new Vector2(50f, 0f), 100f, 90f);
        bool seeRangeZero = PerceptionMath.CanSee(o, faceX, o, 0f, 90f, alwaysBlocked);
        Check(seeInCone && !seeBlocked && !seeOutOfCone && seeSame && seeNoDelegate && !seeRangeZero
              && callsAfterInCone == 1 && callsAfterBlocked == 2 && callsAfterOut == 2 && callsAfterSame == 2 && losCalls == 2,
            "PERC CanSee：视锥内+视线通=true；视线被挡=false；视锥外/同点/range=0 不调用视线委托（同点直接可见）",
            $"calls={callsAfterInCone},{callsAfterBlocked},{callsAfterOut},{callsAfterSame}");

        // 8.3 CanHear：无视角度/遮挡
        bool hearOk = PerceptionMath.CanHear(o, new Vector2(-10f, 0f), 20f)
                      && PerceptionMath.CanHear(o, new Vector2(0f, 20f), 20f)
                      && PerceptionMath.CanHear(o, o, 20f)
                      && !PerceptionMath.CanHear(o, new Vector2(21f, 0f), 20f)
                      && !PerceptionMath.CanHear(o, o, 0f)
                      && !PerceptionMath.CanHear(o, new Vector2(1f, 0f), -3f);
        Check(hearOk, "PERC CanHear：半径内无视方向/遮挡=true；边界=半径 true；超出/半径<=0 false", "-");

        // 8.4 AIPerceptionComponent 元数据
        var percType = typeof(AIPerceptionComponent);
        bool percMeta = HasSceneProp(percType, nameof(AIPerceptionComponent.NavGridAsset), ScenePropertyAssetType.NavGrid)
                        && AllSceneProps(percType, "AI 感知", nameof(AIPerceptionComponent.NavGridAsset),
                            nameof(AIPerceptionComponent.TargetNodeName), nameof(AIPerceptionComponent.TargetTag),
                            nameof(AIPerceptionComponent.VisionRange), nameof(AIPerceptionComponent.VisionAngleDegrees),
                            nameof(AIPerceptionComponent.HearingRange))
                        && RangedProps(percType, nameof(AIPerceptionComponent.VisionRange),
                            nameof(AIPerceptionComponent.VisionAngleDegrees), nameof(AIPerceptionComponent.HearingRange));
        var percNew = new AIPerceptionComponent();
        bool percDefaults = percNew.NavGridAsset == string.Empty && percNew.TargetNodeName == string.Empty && percNew.TargetTag == string.Empty
                            && Near(percNew.VisionRange, 240f) && Near(percNew.VisionAngleDegrees, 90f) && Near(percNew.HearingRange, 120f)
                            && percNew.Grid == null && percNew.TargetNode == null && percNew.DetectedTarget == null
                            && !percNew.HasTarget && !percNew.CanSeeTarget && !percNew.CanHearTarget
                            && percNew.TimeSinceLastSeen == 0f && percNew.FacingDirection == new Vector2(1f, 0f);
        Check(percMeta && percDefaults,
            "PERC 组件元数据：[SceneProperty] 6 项（NavGridAsset AssetType=NavGrid、Category=AI 感知、Label 非空、数值 Min<Max/Step>0）；默认值 240/90/120 与空运行态",
            $"meta={percMeta} defaults={percDefaults}");

        // 8.5 AIPerceptionComponent 运行态（显式 TargetNode；节点无需入场景）
        var scout = new Node("Scout");
        scout.Transform.SetPosition2D(new Vector2(0f, 0f));
        var prey = new Node("Prey");
        prey.Transform.SetPosition2D(new Vector2(100f, 0f));
        var pcomp = scout.AddComponent<AIPerceptionComponent>();
        pcomp.Enabled = true;
        pcomp.TargetNode = prey;
        StepComp(pcomp, Dt);
        bool seeNow = pcomp.ResolvedTarget == prey && pcomp.CanSeeTarget && pcomp.CanHearTarget && pcomp.HasTarget
                      && pcomp.DetectedTarget == prey && pcomp.LastKnownTargetPosition == new Vector2(100f, 0f)
                      && pcomp.TimeSinceLastSeen == 0f && NearV(pcomp.FacingDirection, new Vector2(1f, 0f));
        // 目标移到正后方（(-100,0)）：视锥外；距离 100<=120 可听
        prey.Transform.SetPosition2D(new Vector2(-100f, 0f));
        StepComp(pcomp, 0.1f);
        bool hearOnly = !pcomp.CanSeeTarget && pcomp.CanHearTarget && pcomp.HasTarget && pcomp.DetectedTarget == prey
                        && pcomp.LastKnownTargetPosition == new Vector2(-100f, 0f)
                        && Near(pcomp.TimeSinceLastSeen, 0.1f);
        StepComp(pcomp, 0.1f);
        bool hearOnlyTime = !pcomp.CanSeeTarget && pcomp.CanHearTarget && Near(pcomp.TimeSinceLastSeen, 0.2f);
        // 目标移到 (-300,0)：看不到也听不到（>120）
        prey.Transform.SetPosition2D(new Vector2(-300f, 0f));
        StepComp(pcomp, 0.1f);
        bool lost = !pcomp.CanSeeTarget && !pcomp.CanHearTarget && !pcomp.HasTarget && pcomp.DetectedTarget == null
                    && pcomp.LastKnownTargetPosition == new Vector2(-100f, 0f) && Near(pcomp.TimeSinceLastSeen, 0.3f);
        // 再回到前方：看到后清零计时并更新最近位置
        prey.Transform.SetPosition2D(new Vector2(60f, 0f));
        StepComp(pcomp, 0.1f);
        bool seenAgain = pcomp.CanSeeTarget && pcomp.HasTarget && pcomp.DetectedTarget == prey
                         && pcomp.LastKnownTargetPosition == new Vector2(60f, 0f) && pcomp.TimeSinceLastSeen == 0f;
        Check(seeNow && hearOnly && hearOnlyTime && lost && seenAgain,
            "PERC 组件：看到⇒LastKnown 更新+计时清零；背后仅听到⇒HasTarget/DetectedTarget 且 LastKnown 更新但计时累加；听不到⇒DetectedTarget=null/LastKnown 保留/计时累加；再看到⇒恢复",
            $"time={pcomp.TimeSinceLastSeen:0.##} last={Fmt(pcomp.LastKnownTargetPosition)}");

        // 朝向旋转 90° ⇒ 朝 +Y；原 +X 目标不再可见
        var rot = new Node("Rot");
        rot.Transform.SetPosition2D(new Vector2(0f, 0f));
        rot.Transform.SetRotation2D(MathF.PI / 2f);
        var rotTarget = new Node("RotTarget");
        rotTarget.Transform.SetPosition2D(new Vector2(80f, 0f));
        var rcomp = rot.AddComponent<AIPerceptionComponent>();
        rcomp.Enabled = true;
        rcomp.TargetNode = rotTarget;
        rcomp.HearingRange = 0f;
        StepComp(rcomp, Dt);
        bool facingOk = NearV(rcomp.FacingDirection, new Vector2(0f, 1f), 0.01f) && !rcomp.CanSeeTarget;
        rotTarget.Transform.SetPosition2D(new Vector2(0f, 80f));
        StepComp(rcomp, Dt);
        bool facingSees = rcomp.CanSeeTarget && rcomp.DetectedTarget == rotTarget;
        Check(facingOk && facingSees, "PERC 组件朝向：Transform 旋转 90° ⇒ FacingDirection=(0,1)；+Y 目标可见、+X 目标不可见",
            $"facing={Fmt(rcomp.FacingDirection)}");

        // 网格遮挡：墙挡视线 ⇒ 不看到；近距离可听 ⇒ 听到
        var pgrid = MakeGrid(10, 5, 32f);
        for (int y = 0; y < 5; y++) pgrid.SetBlocked(4, y, true); // 整列墙
        var blockedScout = new Node("BlockedScout");
        blockedScout.Transform.SetPosition2D(pgrid.CellCenter(1, 2)); // (48,80)
        var blockedTarget = new Node("BlockedTarget");
        blockedTarget.Transform.SetPosition2D(pgrid.CellCenter(7, 2)); // (240,80)，距离 192<=240、>120
        var bcomp = blockedScout.AddComponent<AIPerceptionComponent>();
        bcomp.Enabled = true;
        bcomp.TargetNode = blockedTarget;
        bcomp.Grid = pgrid;
        StepComp(bcomp, Dt);
        bool blockedNoSee = !bcomp.CanSeeTarget && !bcomp.CanHearTarget && !bcomp.HasTarget;
        // 无网格 ⇒ 无遮挡 ⇒ 可见
        bcomp.Grid = null;
        bcomp.TargetNode = blockedTarget;
        blockedTarget.Transform.SetPosition2D(pgrid.CellCenter(6, 2)); // (208,80) 距离 160<=240
        StepComp(bcomp, Dt);
        bool noGridSee = bcomp.CanSeeTarget && bcomp.HasTarget;
        // 有网格 + 目标在墙另一侧近处：看到被挡，但听觉 92<=120 命中
        bcomp.Grid = pgrid;
        blockedTarget.Transform.SetPosition2D(new Vector2(140f, 80f)); // 距 92<=120，仍隔墙（墙 x=4 在 128..160）
        StepComp(bcomp, Dt);
        bool blockedHeard = !bcomp.CanSeeTarget && bcomp.CanHearTarget && bcomp.HasTarget && bcomp.DetectedTarget == blockedTarget;
        Check(blockedNoSee && noGridSee && blockedHeard,
            "PERC 组件网格遮挡：Grid 墙挡视线⇒看不到（无网格⇒可见）；隔墙近距⇒看不到但听到（HasTarget=true、DetectedTarget 非空）",
            $"blocked={blockedNoSee} noGrid={noGridSee} heard={blockedHeard}");

        // Enabled=false：保留上次结果、不累加时间
        var dis = new Node("Dis");
        dis.Transform.SetPosition2D(Vector2.Zero);
        var disTarget = new Node("DisTarget");
        disTarget.Transform.SetPosition2D(new Vector2(40f, 0f));
        var dcomp = dis.AddComponent<AIPerceptionComponent>();
        dcomp.Enabled = true;
        dcomp.TargetNode = disTarget;
        StepComp(dcomp, Dt);
        bool beforeDisable = dcomp.CanSeeTarget && dcomp.TimeSinceLastSeen == 0f;
        disTarget.Transform.SetPosition2D(new Vector2(-500f, 0f));
        dcomp.Enabled = false;
        StepComp(dcomp, 0.5f);
        StepComp(dcomp, 0.5f);
        bool disabledOk = beforeDisable && dcomp.CanSeeTarget == true && dcomp.CanHearTarget == true
                          && dcomp.HasTarget && dcomp.DetectedTarget == disTarget && dcomp.TimeSinceLastSeen == 0f;
        // 无目标：ResolvedTarget=null，DetectedTarget=null，计时累加
        dcomp.Enabled = true;
        dcomp.TargetNode = null;
        StepComp(dcomp, 0.1f);
        bool noTargetOk = dcomp.ResolvedTarget == null && !dcomp.HasTarget && dcomp.DetectedTarget == null
                          && Near(dcomp.TimeSinceLastSeen, 0.1f);
        Check(disabledOk && noTargetOk, "PERC 组件 Enabled=false：保留上次结果且不累加计时；无目标⇒ResolvedTarget/DetectedTarget=null、仅计时累加",
            $"disabled={disabledOk} noTarget={noTargetOk}");
    }


    // ======================================================================
    //  9. Blackboard + 条件运算符
    // ======================================================================
    private static void SectionBlackboardAndConditions()
    {
        Console.WriteLine("--- ai: blackboard & conditions ---");

        var b = new Blackboard();
        // 类型化写入 / 读取
        b.Set("flag", true);
        b.Set("speed", 3.7f);
        b.Set("count", 7);
        b.Set("name", "Guard");
        b.Set("obj", (object?)"hello");
        bool typed = b.Get("flag") is bool bv && bv && b.GetBool("flag")
                     && b.Get("speed") is float fv && Near(fv, 3.7f)
                     && b.Get("count") is int iv && iv == 7
                     && b.Get("name") is string sv && sv == "Guard"
                     && b.GetString("flag") == "true"
                     && b.GetString("speed") == "3.7"
                     && b.GetString("count") == "7"
                     && b.GetString("name") == "Guard";
        Check(typed, "BB 类型化 Set/Get：bool/float/int/string/object 原样保存；GetString 归一（true/3.7/7）", "-");

        // 转换读取
        b.Set("numStr", "42.5");
        b.Set("intStr", "42");
        b.Set("boolStr", "true");
        b.Set("boolStr2", "false");
        b.Set("boolStr3", "0");
        b.Set("boolStr4", "1");
        b.Set("boolStr5", "abc");
        b.Set("neg", -3.7f);
        b.Set("nan", float.NaN);
        b.Set("inf", float.PositiveInfinity);
        b.Set("nullKey", (object?)null);
        bool conversions = Near(b.GetFloat("numStr"), 42.5f) && b.GetInt("intStr") == 42
                           && b.GetBool("boolStr") && !b.GetBool("boolStr2") && !b.GetBool("boolStr3")
                           && b.GetBool("boolStr4") && b.GetBool("boolStr5")
                           && b.GetInt("neg") == -3 && Near(b.GetFloat("neg"), -3.7f)
                           && !b.GetBool("nan") && b.GetBool("inf")
                           && b.GetInt("speed") == 3 && b.GetBool("count")
                           && Near(b.GetFloat("flag", 9f), 9f) && b.GetInt("name", -1) == -1;
        Check(conversions, "BB 转换读取：数值字符串互转；GetInt 向零截断；GetBool 归一（true/false/非零/非空串真、NaN 假）；不可转换回退 fallback",
            $"boolStr5={b.GetBool("boolStr5")} neg={b.GetInt("neg")} nan={b.GetBool("nan")}");

        // 缺失键 / null 值 / 空键 / 大小写
        bool missing = b.Get("missing") == null && !b.TryGet("missing", out _) && !b.Has("missing")
                       && b.GetBool("missing", true) && Near(b.GetFloat("missing", -2.5f), -2.5f)
                       && b.GetInt("missing", -7) == -7 && b.GetString("missing", "fb") == "fb"
                       && b.Has("nullKey") && b.Get("nullKey") == null && b.TryGet("nullKey", out object? nv) && nv == null
                       && !b.GetBool("nullKey") && b.GetString("nullKey", "fb") == "fb"
                       && b.Has("name") && !b.Has("Name") && b.Get("Name") == null;
        b.Set("", 1);
        b.Set((string)null!, 2);
        Check(missing && !b.Has("") && !b.TryGet("", out _) && b.Get("") == null,
            "BB 缺失/null/空键/大小写：缺失 fallback；null 值存在但 Get=null（Has/TryGet 可区分）；空键写入忽略；键区分大小写",
            $"count={b.Values.Count}");

        // Changed 事件：Set 每次触发（含同值）；Remove 存在才触发；Clear 每键一次
        var events = new List<(string Key, object? Value)>();
        b.Changed += (k, v) => events.Add((k, v));
        b.Set("evt", 1);
        b.Set("evt", 1);
        b.Set("evt", 2);
        b.Remove("evt");
        b.Remove("evt"); // 不存在：不触发
        bool evtOk = events.Count == 4
                     && events[0].Key == "evt" && events[0].Value is int e0 && e0 == 1
                     && events[1].Value is int e1 && e1 == 1
                     && events[2].Value is int e2 && e2 == 2
                     && events[3].Key == "evt" && events[3].Value == null;
        // Clear：对每个被移除键各触发一次
        var cb = new Blackboard();
        var clearEvents = new List<string>();
        cb.Set("a", 1);
        cb.Set("b", 2);
        cb.Changed += (k, _) => clearEvents.Add(k);
        cb.Clear();
        bool clearOk = cb.Values.Count == 0 && clearEvents.Count == 2 && clearEvents.Contains("a") && clearEvents.Contains("b")
                       && cb.Get("a") == null;
        cb.Clear(); // 空黑板不触发
        Check(evtOk && clearOk && clearEvents.Count == 2,
            "BB Changed 事件：Set 每次触发（含同值）携带新值；Remove 存在才触发(null；不存在不触发)；Clear 每键一次且空黑板不重复",
            $"events={events.Count} clear={clearEvents.Count}");

        // 条件运算符
        var board = new Blackboard();
        board.Set("bTrue", true);
        board.Set("bFalse", false);
        board.Set("f", 5.0f);
        board.Set("i", 2);
        board.Set("zero", 0);
        board.Set("s", "Hello");
        board.Set("numText", "10");
        board.Set("textNum", "1.50001");
        board.Set("nullVal", (object?)null);

        bool eqOk = Cond(board, "bTrue", AIConditionOperator.Equals, "true")
                    && Cond(board, "bTrue", AIConditionOperator.Equals, "TRUE")
                    && !Cond(board, "bTrue", AIConditionOperator.Equals, "false")
                    && Cond(board, "f", AIConditionOperator.Equals, "5")
                    && Cond(board, "f", AIConditionOperator.Equals, "5.00001")
                    && !Cond(board, "f", AIConditionOperator.Equals, "5.001")
                    && Cond(board, "i", AIConditionOperator.Equals, "2.0")
                    && Cond(board, "numText", AIConditionOperator.Equals, "10")
                    && Cond(board, "s", AIConditionOperator.Equals, "hello")
                    && !Cond(board, "s", AIConditionOperator.Equals, "world")
                    && !Cond(board, "missing", AIConditionOperator.Equals, "x")
                    && Cond(board, "textNum", AIConditionOperator.Equals, "1.5");
        Check(eqOk, "COND Eq：数值相等容差 |a-b|<1e-4；否则字符串忽略大小写；bool/数值字符串；缺失键 false",
            "Eq ok");

        bool neqOk = Cond(board, "i", AIConditionOperator.NotEquals, "3")
                     && !Cond(board, "i", AIConditionOperator.NotEquals, "2")
                     && !Cond(board, "i", AIConditionOperator.NotEquals, "2.00005")
                     && Cond(board, "s", AIConditionOperator.NotEquals, "world")
                     && Cond(board, "missing", AIConditionOperator.NotEquals, "anything")
                     && !Cond(board, "bTrue", AIConditionOperator.NotEquals, "TRUE");
        Check(neqOk, "COND Neq：数值容差内不算不等；缺失键恒 true；字符串忽略大小写", "Neq ok");

        bool orderOk = Cond(board, "f", AIConditionOperator.Greater, "4.9")
                       && !Cond(board, "f", AIConditionOperator.Greater, "5")
                       && Cond(board, "f", AIConditionOperator.GreaterOrEqual, "5")
                       && !Cond(board, "f", AIConditionOperator.GreaterOrEqual, "5.1")
                       && Cond(board, "f", AIConditionOperator.Less, "5.1")
                       && !Cond(board, "f", AIConditionOperator.Less, "5")
                       && Cond(board, "f", AIConditionOperator.LessOrEqual, "5")
                       && !Cond(board, "f", AIConditionOperator.LessOrEqual, "4.9")
                       && Cond(board, "numText", AIConditionOperator.Greater, "9")
                       && !Cond(board, "s", AIConditionOperator.Greater, "1")
                       && !Cond(board, "f", AIConditionOperator.Greater, "abc")
                       && !Cond(board, "missing", AIConditionOperator.Less, "10")
                       && !Cond(board, "bTrue", AIConditionOperator.Greater, "0");
        Check(orderOk, "COND Gt/Gte/Lt/Lte：仅数值比较（数值字符串可）；非数值/缺失/bool 恒 false", "ordering ok");

        bool truthyOk = Cond(board, "bTrue", AIConditionOperator.IsTrue, "")
                        && !Cond(board, "bFalse", AIConditionOperator.IsTrue, "")
                        && !Cond(board, "zero", AIConditionOperator.IsTrue, "")
                        && Cond(board, "i", AIConditionOperator.IsTrue, "")
                        && Cond(board, "s", AIConditionOperator.IsTrue, "")
                        && !Cond(board, "missing", AIConditionOperator.IsTrue, "")
                        && !Cond(board, "nullVal", AIConditionOperator.IsTrue, "")
                        && Cond(board, "bFalse", AIConditionOperator.IsFalse, "")
                        && Cond(board, "zero", AIConditionOperator.IsFalse, "")
                        && Cond(board, "missing", AIConditionOperator.IsFalse, "")
                        && Cond(board, "nullVal", AIConditionOperator.IsFalse, "")
                        && !Cond(board, "bTrue", AIConditionOperator.IsFalse, "")
                        && !Cond(board, "s", AIConditionOperator.IsFalse, "")
                        && !Cond(board, "i", AIConditionOperator.IsFalse, "");
        Check(truthyOk, "COND IsTrue/IsFalse：bool/非零数值/非空字符串归一；零/缺失/null 为假；IsFalse 为取反", "truthy ok");

        bool setOk = !Cond(board, "missing", AIConditionOperator.IsSet, "")
                     && Cond(board, "missing", AIConditionOperator.IsNotSet, "")
                     && Cond(board, "nullVal", AIConditionOperator.IsSet, "")
                     && !Cond(board, "nullVal", AIConditionOperator.IsNotSet, "")
                     && Cond(board, "bTrue", AIConditionOperator.IsSet, "")
                     && !Cond(board, "bTrue", AIConditionOperator.IsNotSet, "");
        Check(setOk, "COND IsSet/IsNotSet：按键是否存在（值为 null 也算已设置）", "set ok");

        // 空键条件恒 false（包括 IsNotSet）+ null 黑板
        var emptyKey = new AICondition("", AIConditionOperator.IsNotSet, "");
        var blankKey = new AICondition("   ", AIConditionOperator.IsNotSet, "");
        bool emptyOk = !emptyKey.Evaluate(board) && !blankKey.Evaluate(board)
                       && !new AICondition("bTrue", AIConditionOperator.IsTrue, "").Evaluate(null!)
                       && !new AICondition("s", AIConditionOperator.Equals, "Hello").Evaluate(null!);
        Check(emptyOk, "COND 空键/空白键条件恒 false（即使 IsNotSet）；board=null 恒 false", "-");

        var defCond = new AICondition();
        var ctorCond = new AICondition("k", AIConditionOperator.NotEquals, "v");
        Check(defCond.Key == "" && defCond.Operator == AIConditionOperator.Equals && defCond.Value == ""
              && ctorCond.Key == "k" && ctorCond.Operator == AIConditionOperator.NotEquals && ctorCond.Value == "v"
              && AICondition.NumericEpsilon == 1e-4,
            "COND 模型：默认构造（空键/Eq/空值）；构造赋值；NumericEpsilon=1e-4", "-");
    }

    private static bool Cond(Blackboard board, string key, AIConditionOperator op, string value)
        => new AICondition(key, op, value).Evaluate(board);

    // ======================================================================
    //  10. FSM：模型/校验/实例语义/事件/AnyState/优先级/最短停留/ForceState/Reset
    // ======================================================================
    private static AIStateMachine BuildGuardMachine()
    {
        var m = new AIStateMachine("Guard", "Patrol");
        m.Parameters.Add(new AIParameterDefinition("targetVisible", AIParameterType.Bool, "false"));
        m.Parameters.Add(new AIParameterDefinition("targetDistance", AIParameterType.Float, "0"));
        m.States.Add(new AIStateDefinition("Patrol", "patrol"));
        m.States.Add(new AIStateDefinition("Chase", "chase"));
        m.States.Add(new AIStateDefinition("Attack", "attack"));
        m.Transitions.Add(new AIStateTransitionDefinition("Patrol", "Chase")
        {
            Conditions = { new AICondition("targetVisible", AIConditionOperator.Equals, "true") },
        });
        m.Transitions.Add(new AIStateTransitionDefinition("Chase", "Attack")
        {
            Conditions = { new AICondition("targetDistance", AIConditionOperator.Less, "1.5") },
        });
        m.Transitions.Add(new AIStateTransitionDefinition("Chase", "Patrol")
        {
            Conditions = { new AICondition("targetVisible", AIConditionOperator.Equals, "false") },
        });
        return m;
    }

    private static AIStateMachine BuildStateMachine(string initial, params string[] states)
    {
        var m = new AIStateMachine("M", initial);
        foreach (string s in states) m.States.Add(new AIStateDefinition(s));
        return m;
    }

    private static void SectionStateMachine()
    {
        Console.WriteLine("--- ai: fsm instance ---");

        var guard = BuildGuardMachine();
        var issues = guard.Validate();
        Check(issues.Count == 0, "FSM Validate：计划示例 Guard 状态机无问题", issues.Count == 0 ? "ok" : string.Join(" | ", issues.Take(3)));

        // 初始状态 / 默认参数 / 初始进入不发事件
        var inst = new AIStateMachineInstance(guard);
        var stateEvents = new List<(string From, string To)>();
        var firedEvents = new List<AIStateTransitionDefinition>();
        var order = new List<string>();
        inst.StateChanged += (from, to) => { stateEvents.Add((from, to)); order.Add("changed"); };
        inst.TransitionFired += t => { firedEvents.Add(t); order.Add("fired"); };
        bool initOk = inst.CurrentState == "Patrol" && inst.PreviousState == "" && inst.StateTime == 0f
                      && inst.TotalTime == 0f && inst.TransitionCount == 0 && inst.Machine == guard
                      && inst.Blackboard.GetBool("targetVisible") == false
                      && Near(inst.Blackboard.GetFloat("targetDistance"), 0f)
                      && stateEvents.Count == 0 && firedEvents.Count == 0;
        Check(initOk, "FSM 初始：CurrentState=initialState；PreviousState 空；计时/计数 0；参数默认值写入黑板；初始进入不触发事件",
            $"state={inst.CurrentState} events={stateEvents.Count}");

        // 无满足条件：不切换；时间累加
        inst.Tick(0.1f);
        bool stay = inst.CurrentState == "Patrol" && Near(inst.StateTime, 0.1f) && Near(inst.TotalTime, 0.1f)
                    && inst.TransitionCount == 0 && stateEvents.Count == 0;
        // 条件满足：Patrol→Chase；TransitionFired 先于 StateChanged
        inst.SetParameter("targetVisible", true);
        inst.Tick(0.1f);
        bool moved = inst.CurrentState == "Chase" && inst.PreviousState == "Patrol"
                     && inst.StateTime == 0f && Near(inst.TotalTime, 0.2f) && inst.TransitionCount == 1
                     && firedEvents.Count == 1 && ReferenceEquals(firedEvents[0], guard.Transitions[0])
                     && stateEvents.Count == 1 && stateEvents[0] == ("Patrol", "Chase")
                     && order.SequenceEqual(new[] { "fired", "changed" });
        Check(stay && moved, "FSM 过渡：条件不满足停留；满足 ⇒ Patrol→Chase、StateTime 清零、TotalTime 累加、TransitionCount=1、TransitionFired 先于 StateChanged",
            $"state={inst.CurrentState} prev={inst.PreviousState} order=[{string.Join(",", order)}]");

        // 每 Tick 至多一次过渡：A→B（无条件）、B→C（无条件），一帧只到 B
        var chain = BuildStateMachine("A", "A", "B", "C");
        chain.Transitions.Add(new AIStateTransitionDefinition("A", "B"));
        chain.Transitions.Add(new AIStateTransitionDefinition("B", "C"));
        var chainInst = new AIStateMachineInstance(chain);
        chainInst.Tick(Dt);
        bool oneStep = chainInst.CurrentState == "B" && chainInst.TransitionCount == 1;
        chainInst.Tick(Dt);
        bool twoSteps = chainInst.CurrentState == "C" && chainInst.TransitionCount == 2;
        Check(oneStep && twoSteps, "FSM 每 Tick 至多触发一次过渡：A→B→C 需两帧（无条件过渡亦然）",
            $"after1={chainInst.CurrentState} after2={chainInst.CurrentState}");

        // 空条件列表：All/Any 均视为无条件通过
        var emptyAll = BuildStateMachine("A", "A", "B");
        emptyAll.Transitions.Add(new AIStateTransitionDefinition("A", "B", AIConditionLogic.All));
        var emptyAny = BuildStateMachine("A", "A", "B");
        emptyAny.Transitions.Add(new AIStateTransitionDefinition("A", "B", AIConditionLogic.Any));
        var ea = new AIStateMachineInstance(emptyAll);
        var eany = new AIStateMachineInstance(emptyAny);
        ea.Tick(Dt); eany.Tick(Dt);
        Check(ea.CurrentState == "B" && eany.CurrentState == "B", "FSM 空条件列表：All 与 Any 均视为无条件通过",
            $"all={ea.CurrentState} any={eany.CurrentState}");

        // All / Any 条件组合
        var allM = BuildStateMachine("A", "A", "B");
        allM.Parameters.Add(new AIParameterDefinition("p1", AIParameterType.Bool, "true"));
        allM.Parameters.Add(new AIParameterDefinition("p2", AIParameterType.Bool, "false"));
        allM.Transitions.Add(new AIStateTransitionDefinition("A", "B", AIConditionLogic.All)
        {
            Conditions = { new AICondition("p1", AIConditionOperator.IsTrue), new AICondition("p2", AIConditionOperator.IsTrue) },
        });
        var anyM = BuildStateMachine("A", "A", "B");
        anyM.Parameters.Add(new AIParameterDefinition("p1", AIParameterType.Bool, "true"));
        anyM.Parameters.Add(new AIParameterDefinition("p2", AIParameterType.Bool, "false"));
        anyM.Transitions.Add(new AIStateTransitionDefinition("A", "B", AIConditionLogic.Any)
        {
            Conditions = { new AICondition("p2", AIConditionOperator.IsTrue), new AICondition("p1", AIConditionOperator.IsTrue) },
        });
        var allInst = new AIStateMachineInstance(allM);
        var anyInst = new AIStateMachineInstance(anyM);
        allInst.Tick(Dt);
        anyInst.Tick(Dt);
        bool allBlocked = allInst.CurrentState == "A";
        bool anyPassed = anyInst.CurrentState == "B";
        allInst.SetParameter("p2", true);
        allInst.Tick(Dt);
        Check(allBlocked && anyPassed && allInst.CurrentState == "B",
            "FSM All/Any：All 需全部条件成立（一个 false 不触发）；Any 任一成立即触发",
            $"allBlocked={allBlocked} any={anyPassed}");

        // AnyState：*→Alert；不重复进入当前状态；空 From 视为 AnyState
        var anyStateM = BuildStateMachine("Patrol", "Patrol", "Chase", "Alert");
        anyStateM.Parameters.Add(new AIParameterDefinition("alert", AIParameterType.Bool, "false"));
        anyStateM.Transitions.Add(new AIStateTransitionDefinition("*", "Alert")
        {
            Conditions = { new AICondition("alert", AIConditionOperator.IsTrue) },
        });
        anyStateM.Transitions.Add(new AIStateTransitionDefinition("Patrol", "Chase")
        {
            Conditions = { new AICondition("alert", AIConditionOperator.IsFalse) },
        });
        var anyStateInst = new AIStateMachineInstance(anyStateM);
        anyStateInst.Tick(Dt);
        bool toChase = anyStateInst.CurrentState == "Chase";
        anyStateInst.SetParameter("alert", true);
        anyStateInst.Tick(Dt);
        bool toAlert = anyStateInst.CurrentState == "Alert" && anyStateInst.TransitionCount == 2;
        anyStateInst.Tick(Dt);
        bool noReenter = anyStateInst.CurrentState == "Alert" && anyStateInst.TransitionCount == 2;
        var emptyFromM = BuildStateMachine("A", "A", "B");
        emptyFromM.Transitions.Add(new AIStateTransitionDefinition("", "B"));
        bool emptyFromAny = emptyFromM.Transitions[0].IsAnyState
                            && new AIStateTransitionDefinition("", "B").IsAnyState
                            && new AIStateTransitionDefinition(null!, "B").IsAnyState
                            && new AIStateTransitionDefinition("*", "B").IsAnyState
                            && !new AIStateTransitionDefinition("A", "B").IsAnyState;
        var efInst = new AIStateMachineInstance(emptyFromM);
        efInst.Tick(Dt);
        Check(toChase && toAlert && noReenter && emptyFromAny && efInst.CurrentState == "B",
            "FSM AnyState：* 过渡从任意状态可触发；不重复进入当前状态；From 为空/null 亦视为 AnyState",
            $"chase={toChase} alert={toAlert} noReenter={noReenter} emptyFrom={emptyFromAny}");

        // 优先级：大者先判；同优先级声明顺序
        var prioM = BuildStateMachine("A", "A", "B", "C");
        prioM.Transitions.Add(new AIStateTransitionDefinition("A", "B", priority: 1));
        prioM.Transitions.Add(new AIStateTransitionDefinition("A", "C", priority: 5));
        var prioInst = new AIStateMachineInstance(prioM);
        prioInst.Tick(Dt);
        bool higherWins = prioInst.CurrentState == "C" && prioInst.TransitionCount == 1;
        var tieM = BuildStateMachine("A", "A", "B", "C");
        tieM.Transitions.Add(new AIStateTransitionDefinition("A", "B", priority: 3));
        tieM.Transitions.Add(new AIStateTransitionDefinition("A", "C", priority: 3));
        var tieInst = new AIStateMachineInstance(tieM);
        tieInst.Tick(Dt);
        bool tieOrder = tieInst.CurrentState == "B";
        Check(higherWins && tieOrder, "FSM 优先级：priority 大者先判；同优先级按声明顺序（B 先于 C）",
            $"higher={prioInst.CurrentState} tie={tieInst.CurrentState}");

        // MinimumDuration：当前状态停留时间满足才触发
        var minM = BuildStateMachine("A", "A", "B");
        minM.Transitions.Add(new AIStateTransitionDefinition("A", "B", minimumDuration: 0.5f));
        var minInst = new AIStateMachineInstance(minM);
        minInst.Tick(0.3f);
        bool minStay1 = minInst.CurrentState == "A";
        minInst.Tick(0.19f); // 0.49 < 0.5
        bool minStay2 = minInst.CurrentState == "A";
        minInst.Tick(0.02f); // 0.51 >= 0.5
        bool minFire = minInst.CurrentState == "B" && minInst.TransitionCount == 1 && minInst.StateTime == 0f;
        Check(minStay1 && minStay2 && minFire, "FSM MinimumDuration：停留 0.49s 不触发、0.51s 触发；进入新状态后 StateTime 清零",
            $"state={minInst.CurrentState} count={minInst.TransitionCount}");

        // 未知 From/To 运行时忽略
        var unkM = BuildStateMachine("A", "A", "B");
        unkM.Transitions.Add(new AIStateTransitionDefinition("Ghost", "B"));
        unkM.Transitions.Add(new AIStateTransitionDefinition("A", "Missing"));
        unkM.Transitions.Add(new AIStateTransitionDefinition("A", ""));
        var unkInst = new AIStateMachineInstance(unkM);
        unkInst.Tick(Dt);
        bool unkIgnored = unkInst.CurrentState == "A" && unkInst.TransitionCount == 0;
        Check(unkIgnored, "FSM 未知 From/To/空 To：保留在模型但运行时忽略（不触发）", $"state={unkInst.CurrentState} count={unkInst.TransitionCount}");

        // ForceState：合法切换触发 StateChanged、不计 TransitionCount/不触发 TransitionFired；未知忽略
        var fsM = BuildStateMachine("A", "A", "B", "C");
        fsM.Transitions.Add(new AIStateTransitionDefinition("A", "B"));
        var fsInst = new AIStateMachineInstance(fsM);
        var fsState = new List<(string, string)>();
        var fsFired = new List<AIStateTransitionDefinition>();
        fsInst.StateChanged += (f, t) => fsState.Add((f, t));
        fsInst.TransitionFired += t => fsFired.Add(t);
        fsInst.Tick(0.2f); // A→B
        fsInst.SetParameter("x", 1);
        fsInst.ForceState("C");
        bool forceOk = fsInst.CurrentState == "C" && fsInst.PreviousState == "B" && fsInst.StateTime == 0f
                       && fsInst.TransitionCount == 1 && fsState.Count == 2 && fsState[1] == ("B", "C")
                       && fsFired.Count == 1;
        fsInst.ForceState("Nope");
        fsInst.ForceState("");
        bool forceUnknown = fsInst.CurrentState == "C" && fsInst.PreviousState == "B" && fsState.Count == 2;
        Check(forceOk && forceUnknown, "FSM ForceState：合法切换触发 StateChanged/更新 PreviousState/清零 StateTime；不计过渡计数、不触发 TransitionFired；未知/空忽略",
            $"state={fsInst.CurrentState} prev={fsInst.PreviousState} count={fsInst.TransitionCount} events={fsState.Count}");

        // CanTransitionTo：结构性判断（不评估条件）
        var canM = BuildStateMachine("A", "A", "B", "C", "Alert");
        canM.Transitions.Add(new AIStateTransitionDefinition("A", "B"));
        canM.Transitions.Add(new AIStateTransitionDefinition("B", "C"));
        canM.Transitions.Add(new AIStateTransitionDefinition("*", "Alert"));
        var canInst = new AIStateMachineInstance(canM);
        bool canOk = canInst.CanTransitionTo("B") && !canInst.CanTransitionTo("C") && !canInst.CanTransitionTo("A")
                     && canInst.CanTransitionTo("Alert") && !canInst.CanTransitionTo("Nope") && !canInst.CanTransitionTo("");
        canInst.ForceState("Alert");
        bool canSelf = !canInst.CanTransitionTo("Alert");
        canInst.ForceState("B");
        bool canFromB = canInst.CanTransitionTo("C") && !canInst.CanTransitionTo("B") && canInst.CanTransitionTo("Alert");
        Check(canOk && canSelf && canFromB,
            "FSM CanTransitionTo：按图结构判断（源=当前或 AnyState、目标存在）；AnyState 到当前状态自身不算；未知/空 false",
            $"ok={canOk} self={canSelf} fromB={canFromB}");

        // Reset：回初始状态、清零计时/计数、黑板清空并重写默认值、不发事件
        var resetM = BuildGuardMachine();
        resetM.Parameters.Add(new AIParameterDefinition("lvl", AIParameterType.Int, "3"));
        resetM.Parameters.Add(new AIParameterDefinition("tagText", AIParameterType.String, "abc"));
        var resInst = new AIStateMachineInstance(resetM);
        resInst.SetParameter("targetVisible", true);
        resInst.SetParameter("targetDistance", 1.2f);
        resInst.SetParameter("lvl", 9);
        resInst.SetParameter("customKey", "keep?");
        resInst.Tick(0.3f); // Patrol→Chase
        resInst.Tick(0.3f); // Chase→Attack (distance 1.2 < 1.5)
        bool beforeReset = resInst.CurrentState == "Attack" && resInst.TransitionCount == 2 && resInst.PreviousState == "Chase";
        var resEvents = new List<string>();
        resInst.StateChanged += (f, t) => resEvents.Add(f + ">" + t);
        resInst.TransitionFired += _ => resEvents.Add("fired");
        resInst.Reset();
        bool resetOk = beforeReset && resInst.CurrentState == "Patrol" && resInst.PreviousState == ""
                       && resInst.StateTime == 0f && resInst.TotalTime == 0f && resInst.TransitionCount == 0
                       && resInst.Blackboard.GetBool("targetVisible") == false
                       && Near(resInst.Blackboard.GetFloat("targetDistance"), 0f)
                       && resInst.Blackboard.GetInt("lvl") == 3 && resInst.Blackboard.GetString("tagText") == "abc"
                       && !resInst.Blackboard.Has("customKey") && resEvents.Count == 0;
        Check(resetOk, "FSM Reset：回初始状态/PreviousState 空/计时与计数清零/黑板清空并重写参数默认值/不触发事件",
            $"state={resInst.CurrentState} count={resInst.TransitionCount} events={resEvents.Count}");

        // 初始状态容错：未知/缺失回退第一个状态；无状态空转；有效第二状态
        var unkInit = BuildStateMachine("Ghost", "Idle", "Run");
        var unkInitInst = new AIStateMachineInstance(unkInit);
        var missInit = BuildStateMachine("", "Idle", "Run");
        var missInitInst = new AIStateMachineInstance(missInit);
        var secondInit = BuildStateMachine("Run", "Idle", "Run");
        var secondInitInst = new AIStateMachineInstance(secondInit);
        var noStates = new AIStateMachine("Empty", "X");
        var noStatesInst = new AIStateMachineInstance(noStates);
        noStatesInst.Tick(1f);
        var noStatesEvents = 0;
        noStatesInst.StateChanged += (_, _) => noStatesEvents++;
        noStatesInst.Tick(1f);
        bool initFallback = unkInitInst.CurrentState == "Idle" && missInitInst.CurrentState == "Idle"
                            && secondInitInst.CurrentState == "Run"
                            && noStatesInst.CurrentState == "" && noStatesInst.TotalTime == 0f
                            && noStatesInst.TransitionCount == 0 && noStatesEvents == 0;
        Check(initFallback, "FSM 初始状态容错：未知/缺失回退第一个状态；合法第二状态生效；无状态 CurrentState=\"\" 且 Tick 空转",
            $"unk={unkInitInst.CurrentState} miss={missInitInst.CurrentState} second={secondInitInst.CurrentState} empty='{noStatesInst.CurrentState}'");

        // 参数默认值类型解析：Bool/Float/Int/String + 无法解析回退类型默认
        var pM = new AIStateMachine("P", "S");
        pM.States.Add(new AIStateDefinition("S"));
        pM.Parameters.Add(new AIParameterDefinition("b1", AIParameterType.Bool, "true"));
        pM.Parameters.Add(new AIParameterDefinition("b2", AIParameterType.Bool, "1"));
        pM.Parameters.Add(new AIParameterDefinition("b3", AIParameterType.Bool, ""));
        pM.Parameters.Add(new AIParameterDefinition("f1", AIParameterType.Float, "2.5"));
        pM.Parameters.Add(new AIParameterDefinition("fBad", AIParameterType.Float, "xyz"));
        pM.Parameters.Add(new AIParameterDefinition("i1", AIParameterType.Int, "-4"));
        pM.Parameters.Add(new AIParameterDefinition("iBad", AIParameterType.Int, "1.5"));
        pM.Parameters.Add(new AIParameterDefinition("s1", AIParameterType.String, "Hi there"));
        pM.Parameters.Add(new AIParameterDefinition("sEmpty", AIParameterType.String, ""));
        var pInst = new AIStateMachineInstance(pM);
        bool paramOk = pInst.Blackboard.GetBool("b1") && pInst.Blackboard.GetBool("b2") && !pInst.Blackboard.GetBool("b3")
                       && Near(pInst.Blackboard.GetFloat("f1"), 2.5f) && Near(pInst.Blackboard.GetFloat("fBad"), 0f)
                       && pInst.Blackboard.GetInt("i1") == -4 && pInst.Blackboard.GetInt("iBad") == 0
                       && pInst.Blackboard.GetString("s1") == "Hi there" && pInst.Blackboard.GetString("sEmpty") == "";
        Check(paramOk, "FSM 参数默认值：Bool(true/1/空)、Float、Int、String 解析；无法解析回退类型默认（0）",
            $"f1={pInst.Blackboard.GetFloat("f1")} i1={pInst.Blackboard.GetInt("i1")}");

        // SetParameter 各重载
        var spInst = new AIStateMachineInstance(BuildGuardMachine());
        spInst.SetParameter("targetVisible", true);
        spInst.SetParameter("targetDistance", 2.25f);
        spInst.SetParameter("iParam", 5);
        spInst.SetParameter("sParam", (string?)null);
        bool setParamOk = spInst.Blackboard.GetBool("targetVisible") && Near(spInst.Blackboard.GetFloat("targetDistance"), 2.25f)
                          && spInst.Blackboard.GetInt("iParam") == 5 && spInst.Blackboard.GetString("sParam") == "";
        Check(setParamOk, "FSM SetParameter 重载：bool/float/int/string（null 归一为空串）写入黑板", "-");

        // Validate：问题清单覆盖
        var bad = new AIStateMachine("Bad", "");
        var badIssues = bad.Validate();
        var badInit = BuildStateMachine("Ghost", "A", "B");
        var badInitIssues = badInit.Validate();
        var dup = BuildStateMachine("A", "A", "A", "B");
        var dupIssues = dup.Validate();
        var badTrans = BuildStateMachine("A", "A", "B");
        badTrans.Transitions.Add(new AIStateTransitionDefinition("Nope", "Missing") { MinimumDuration = -1f });
        badTrans.Transitions.Add(new AIStateTransitionDefinition("A", "B")
        {
            Conditions = { new AICondition("", AIConditionOperator.Greater, "abc") },
        });
        var badTransIssues = badTrans.Validate();
        var badParam = BuildStateMachine("A", "A");
        badParam.Parameters.Add(new AIParameterDefinition("p", AIParameterType.Float, "not-a-number"));
        badParam.Parameters.Add(new AIParameterDefinition("p2", AIParameterType.Bool, "maybe"));
        badParam.Parameters.Add(new AIParameterDefinition("", AIParameterType.Int, "1"));
        var badParamIssues = badParam.Validate();
        bool validateOk = badIssues.Any(s => s.Contains("没有任何状态"))
                          && badInitIssues.Any(s => s.Contains("初始状态"))
                          && dupIssues.Any(s => s.Contains("重复"))
                          && badTransIssues.Any(s => s.Contains("目标状态"))
                          && badTransIssues.Any(s => s.Contains("源状态"))
                          && badTransIssues.Any(s => s.Contains("最短停留"))
                          && badTransIssues.Any(s => s.Contains("缺少参数键"))
                          && badTransIssues.Any(s => s.Contains("不是数值"))
                          && badParamIssues.Any(s => s.Contains("默认值"))
                          && badParamIssues.Any(s => s.Contains("缺少名称"));
        Check(validateOk, "FSM Validate 问题覆盖：无状态/初始状态未知/重名/目标未知/源未知/负最短停留/条件缺 key/大小比较非数值/参数默认值无法解析/参数缺名",
            $"bad={badIssues.Count} dup={dupIssues.Count} trans={badTransIssues.Count} param={badParamIssues.Count}");
    }

    // ======================================================================
    //  11. .aifsm IO
    // ======================================================================
    private const string GuardJson = "{\n" +
        "  \"format\": 1,\n" +
        "  \"name\": \"Guard\",\n" +
        "  \"initialState\": \"Patrol\",\n" +
        "  \"parameters\": [\n" +
        "    { \"name\": \"targetVisible\", \"type\": \"Bool\", \"default\": \"false\" },\n" +
        "    { \"name\": \"targetDistance\", \"type\": \"Float\", \"default\": \"0\" }\n" +
        "  ],\n" +
        "  \"states\": [\n" +
        "    { \"name\": \"Patrol\", \"tag\": \"patrol\" },\n" +
        "    { \"name\": \"Chase\", \"tag\": \"chase\" },\n" +
        "    { \"name\": \"Attack\", \"tag\": \"attack\" }\n" +
        "  ],\n" +
        "  \"transitions\": [\n" +
        "    { \"from\": \"Patrol\", \"to\": \"Chase\", \"logic\": \"All\", \"priority\": 0, \"minimumDuration\": 0.0,\n" +
        "      \"conditions\": [ { \"key\": \"targetVisible\", \"op\": \"Eq\", \"value\": \"true\" } ] },\n" +
        "    { \"from\": \"Chase\", \"to\": \"Attack\", \"conditions\": [ { \"key\": \"targetDistance\", \"op\": \"Lt\", \"value\": \"1.5\" } ] },\n" +
        "    { \"from\": \"Chase\", \"to\": \"Patrol\", \"conditions\": [ { \"key\": \"targetVisible\", \"op\": \"Eq\", \"value\": \"false\" } ] }\n" +
        "  ]\n" +
        "}";

    private static void SectionFsmIo()
    {
        Console.WriteLine("--- ai: aifsm io ---");

        Check(AIStateMachineAssetIO.FormatVersion == 1 && AIStateMachineAssetIO.Extension == ".aifsm",
            "AIFSM 常量：FormatVersion=1 / Extension=.aifsm", $"{AIStateMachineAssetIO.FormatVersion}/{AIStateMachineAssetIO.Extension}");

        var w0 = new List<string>();
        var m = AIStateMachineAssetIO.FromJson(GuardJson, "Fallback", w0);
        bool parsed = m.Name == "Guard" && m.InitialState == "Patrol"
                      && m.States.Count == 3 && m.States[0].Name == "Patrol" && m.States[0].Tag == "patrol"
                      && m.States[1].Name == "Chase" && m.States[1].Tag == "chase"
                      && m.States[2].Name == "Attack" && m.States[2].Tag == "attack"
                      && m.Parameters.Count == 2 && m.Parameters[0].Name == "targetVisible"
                      && m.Parameters[0].Type == AIParameterType.Bool && m.Parameters[0].DefaultValue == "false"
                      && m.Parameters[1].Name == "targetDistance" && m.Parameters[1].Type == AIParameterType.Float
                      && m.Parameters[1].DefaultValue == "0"
                      && m.Transitions.Count == 3
                      && m.Transitions[0].From == "Patrol" && m.Transitions[0].To == "Chase"
                      && m.Transitions[0].Logic == AIConditionLogic.All && m.Transitions[0].Priority == 0
                      && m.Transitions[0].MinimumDuration == 0f
                      && m.Transitions[0].Conditions.Count == 1
                      && m.Transitions[0].Conditions[0].Key == "targetVisible"
                      && m.Transitions[0].Conditions[0].Operator == AIConditionOperator.Equals
                      && m.Transitions[0].Conditions[0].Value == "true"
                      && m.Transitions[1].Conditions[0].Operator == AIConditionOperator.Less
                      && m.Transitions[1].Conditions[0].Value == "1.5"
                      && m.Transitions[2].Conditions[0].Value == "false"
                      && w0.Count == 0 && m.Validate().Count == 0;
        Check(parsed, "AIFSM 解析计划 §2.2 示例：name/initialState/3 状态(含 tag)/2 参数/3 过渡/条件 Eq·Lt；无 warning、Validate 空",
            $"warn={w0.Count} states={m.States.Count} trans={m.Transitions.Count}");

        // 运行时语义与手写示例一致
        var gi = new AIStateMachineInstance(m);
        gi.Tick(Dt);
        bool giStay = gi.CurrentState == "Patrol";
        gi.SetParameter("targetVisible", true);
        gi.Tick(Dt);
        bool giChase = gi.CurrentState == "Chase";
        gi.SetParameter("targetDistance", 1f);
        gi.Tick(Dt);
        bool giAttack = gi.CurrentState == "Attack";
        Check(giStay && giChase && giAttack, "AIFSM 解析出的模型运行时语义：Patrol→Chase→Attack",
            $"{gi.CurrentState}");

        // 往返：ToJson → FromJson 结构等价；写出短运算符名
        string outJson = AIStateMachineAssetIO.ToJson(m);
        bool outShape = outJson.Contains("\"format\": 1") && outJson.Contains("\"name\": \"Guard\"")
                        && outJson.Contains("\"initialState\": \"Patrol\"") && outJson.Contains("\"op\": \"Eq\"")
                        && outJson.Contains("\"op\": \"Lt\"") && outJson.Contains("\"logic\": \"All\"")
                        && outJson.Contains("\"tag\": \"patrol\"");
        var w1 = new List<string>();
        var back = AIStateMachineAssetIO.FromJson(outJson, "Fallback", w1);
        bool roundTrip = back.Name == "Guard" && back.InitialState == "Patrol" && back.States.Count == 3
                         && back.States[1].Tag == "chase" && back.Parameters.Count == 2
                         && back.Parameters[0].Type == AIParameterType.Bool && back.Parameters[1].DefaultValue == "0"
                         && back.Transitions.Count == 3 && back.Transitions[0].Conditions[0].Operator == AIConditionOperator.Equals
                         && back.Transitions[0].Conditions[0].Value == "true"
                         && back.Transitions[1].Conditions[0].Operator == AIConditionOperator.Less
                         && back.Transitions[2].Conditions[0].Value == "false" && w1.Count == 0
                         && back.Validate().Count == 0;
        Check(outShape && roundTrip, "AIFSM 往返：ToJson 写 short op（Eq/Lt）与格式字段；FromJson 读回结构等价、无 warning",
            $"len={outJson.Length} warn={w1.Count}");

        // 运算符全名/大小写不敏感 + 全部 10 种
        var ops = new Dictionary<string, AIConditionOperator>
        {
            ["Eq"] = AIConditionOperator.Equals,
            ["Neq"] = AIConditionOperator.NotEquals,
            ["Gt"] = AIConditionOperator.Greater,
            ["Gte"] = AIConditionOperator.GreaterOrEqual,
            ["Lt"] = AIConditionOperator.Less,
            ["Lte"] = AIConditionOperator.LessOrEqual,
            ["IsTrue"] = AIConditionOperator.IsTrue,
            ["IsFalse"] = AIConditionOperator.IsFalse,
            ["IsSet"] = AIConditionOperator.IsSet,
            ["IsNotSet"] = AIConditionOperator.IsNotSet,
            ["Equals"] = AIConditionOperator.Equals,
            ["NotEquals"] = AIConditionOperator.NotEquals,
            ["Greater"] = AIConditionOperator.Greater,
            ["GreaterOrEqual"] = AIConditionOperator.GreaterOrEqual,
            ["Less"] = AIConditionOperator.Less,
            ["LessOrEqual"] = AIConditionOperator.LessOrEqual,
            ["istrue"] = AIConditionOperator.IsTrue,
            ["isnotset"] = AIConditionOperator.IsNotSet,
        };
        bool opsOk = true;
        string opsDetail = string.Empty;
        foreach (var kv in ops)
        {
            string j = "{\"format\":1,\"width\":1,\"height\":1,\"name\":\"Op\",\"initialState\":\"A\",\"states\":[{\"name\":\"A\"},{\"name\":\"B\"}],\"transitions\":[{\"from\":\"A\",\"to\":\"B\",\"conditions\":[{\"key\":\"k\",\"op\":\"" + kv.Key + "\",\"value\":\"1\"}]}]}";
            var ow = new List<string>();
            var om = AIStateMachineAssetIO.FromJson(j, "Op", ow);
            if (om.Transitions.Count != 1 || om.Transitions[0].Conditions.Count != 1
                || om.Transitions[0].Conditions[0].Operator != kv.Value || ow.Count != 0)
            {
                opsOk = false;
                opsDetail += kv.Key + " ";
            }
        }
        Check(opsOk, "AIFSM 运算符 JSON 短名与枚举全名/大小写不敏感（Eq/Neq/Gt/Gte/Lt/Lte/IsTrue/IsFalse/IsSet/IsNotSet + Equals/GreaterOrEqual/istrue 等）均可解析",
            opsDetail == "" ? "18 forms" : opsDetail);

        // from 缺失/空 = AnyState；逻辑/优先级/最短停留默认；空条件=无条件
        var w2 = new List<string>();
        string flexJson = "{\"format\":1,\"name\":\"Flex\",\"initialState\":\"Idle\",\"states\":[{\"name\":\"Idle\"},{\"name\":\"Alert\"}],\"transitions\":[" +
                          "{\"to\":\"Alert\"}," +
                          "{\"from\":\"\",\"to\":\"Alert\",\"logic\":\"any\",\"priority\":3,\"minimumDuration\":0.25,\"conditions\":[]}," +
                          "{\"from\":\"*\",\"to\":\"Idle\",\"logic\":\"Any\",\"conditions\":[{\"key\":\"x\",\"op\":\"IsSet\"}]}" +
                          "]}";
        var flex = AIStateMachineAssetIO.FromJson(flexJson, "Flex", w2);
        bool flexOk = flex.Transitions.Count == 3
                      && flex.Transitions[0].IsAnyState && flex.Transitions[0].From == "*"
                      && flex.Transitions[0].Logic == AIConditionLogic.All && flex.Transitions[0].Priority == 0
                      && flex.Transitions[0].MinimumDuration == 0f && flex.Transitions[0].Conditions.Count == 0
                      && flex.Transitions[1].IsAnyState && flex.Transitions[1].Logic == AIConditionLogic.Any
                      && flex.Transitions[1].Priority == 3 && Near(flex.Transitions[1].MinimumDuration, 0.25f)
                      && flex.Transitions[1].Conditions.Count == 0
                      && flex.Transitions[2].IsAnyState && flex.Transitions[2].Logic == AIConditionLogic.Any
                      && flex.Transitions[2].Conditions.Count == 1
                      && flex.Transitions[2].Conditions[0].Operator == AIConditionOperator.IsSet
                      && w2.Count == 0;
        Check(flexOk, "AIFSM 缺省/容错：from 缺失或空 ⇒ AnyState(*); logic 缺省 All / any 大小写不敏感; priority/minimumDuration 缺省; 空 conditions 无条件",
            $"warn={w2.Count} trans={flex.Transitions.Count}");

        // 语义警告：format 高版本、未知 operator、未知 type、非法默认值、初始状态缺失/未知、未知 To/From、logic 未知、非整数 priority、缺 name 回退
        var w3 = new List<string>();
        string warnJson = "{\"format\":2,\"initialState\":\"Ghost\",\"parameters\":[" +
                          "{\"name\":\"p1\",\"type\":\"Weird\",\"default\":\"1\"}," +
                          "{\"name\":\"p2\",\"type\":\"Float\",\"default\":\"abc\"}," +
                          "{\"name\":\"p3\",\"type\":\"Int\",\"default\":\"1\"}," +
                          "{\"type\":\"Bool\",\"default\":\"true\"}]," +
                          "\"states\":[{\"name\":\"A\"},{\"name\":\"B\"},{\"name\":\"A\"},{\"tag\":\"x\"}]," +
                          "\"transitions\":[" +
                          "{\"from\":\"Nope\",\"to\":\"Missing\",\"logic\":\"Weird\",\"priority\":1.6,\"minimumDuration\":\"x\",\"conditions\":[{\"key\":\"k\",\"op\":\"Nope\",\"value\":\"1\"}]}," +
                          "{\"from\":\"A\",\"to\":\"B\",\"conditions\":[{\"key\":\"k\",\"op\":\"Gt\",\"value\":\"abc\"}]}," +
                          "{\"from\":\"A\",\"to\":\"\"}" +
                          "]}";
        var wm = AIStateMachineAssetIO.FromJson(warnJson, "FallbackName", w3);
        bool warnOk = wm.Name == "FallbackName"
                      && wm.States.Count == 3 && wm.States[0].Name == "A" && wm.States[1].Name == "B" && wm.States[2].Name == "A"
                      && wm.Parameters.Count == 3 && wm.Parameters[0].Type == AIParameterType.Bool
                      && wm.Parameters[1].Name == "p2" && wm.Parameters[1].Type == AIParameterType.Float
                      && wm.Transitions.Count == 3 && wm.Transitions[0].Priority == 2
                      && wm.Transitions[0].Logic == AIConditionLogic.All
                      && wm.Transitions[0].Conditions[0].Operator == AIConditionOperator.Equals
                      && wm.Transitions[0].From == "Nope" && wm.Transitions[0].To == "Missing"
                      && wm.Transitions[1].Conditions[0].Operator == AIConditionOperator.Greater
                      && wm.Transitions[2].To == ""
                      && w3.Any(s => s.Contains("format"))
                      && w3.Any(s => s.Contains("type"))
                      && w3.Any(s => s.Contains("默认值"))
                      && w3.Any(s => s.Contains("缺少 name"))
                      && w3.Any(s => s.Contains("重复"))
                      && w3.Any(s => s.Contains("运算符"))
                      && w3.Any(s => s.Contains("logic"))
                      && w3.Any(s => s.Contains("四舍五入"))
                      && w3.Any(s => s.Contains("初始状态"))
                      && w3.Any(s => s.Contains("目标状态"))
                      && w3.Any(s => s.Contains("源状态"))
                      && w3.Any(s => s.Contains("缺少目标状态"));
        Check(warnOk, "AIFSM 容错警告：format>1/未知 type/默认值非法/缺 name 回退/状态重名/未知 op/未知 logic/非整数 priority 四舍五入/未知初始/未知 From·To/空 To；未知状态保留在模型",
            $"warn={w3.Count} 保留过渡={wm.Transitions.Count} 保留状态={wm.States.Count}");

        // 未知 From/To 在 Validate 中报告
        var warnIssues = wm.Validate();
        bool warnValidate = warnIssues.Any(s => s.Contains("初始状态"))
                            && warnIssues.Any(s => s.Contains("目标状态"))
                            && warnIssues.Any(s => s.Contains("源状态"))
                            && warnIssues.Any(s => s.Contains("缺少目标状态"))
                            && warnIssues.Any(s => s.Contains("默认值"));
        Check(warnValidate, "AIFSM 未知 From/To/初始状态保留模型后由 Validate 报告（便于编辑器修复）",
            $"issues={warnIssues.Count}");

        // 初始状态缺失警告
        var w4 = new List<string>();
        var noInit = AIStateMachineAssetIO.FromJson("{\"format\":1,\"name\":\"N\",\"states\":[{\"name\":\"A\"},{\"name\":\"B\"}]}", "N", w4);
        bool noInitOk = noInit.InitialState == "" && w4.Any(s => s.Contains("initialState") || s.Contains("初始状态"))
                        && new AIStateMachineInstance(noInit).CurrentState == "A";
        Check(noInitOk, "AIFSM 缺 initialState：warning + 实例回退第一个状态（A）", $"warn={w4.Count}");

        // 坏输入：FromJson 抛、TryFromJson/TryLoadFromBytes 返回 null + warning
        var wBad = new List<string>();
        bool throwOk = Throws<Exception>(() => AIStateMachineAssetIO.FromJson("{not json", "Bad"))
                       && Throws<Exception>(() => AIStateMachineAssetIO.FromJson("", "Bad"))
                       && Throws<Exception>(() => AIStateMachineAssetIO.FromJson("[]", "Bad"))
                       && Throws<Exception>(() => AIStateMachineAssetIO.FromJson(null!, "Bad"));
        var t1 = AIStateMachineAssetIO.TryFromJson("{not json", "Bad", wBad);
        var t2 = AIStateMachineAssetIO.TryFromJson("[]", "Bad", wBad);
        var t3 = AIStateMachineAssetIO.TryLoadFromBytes(new byte[] { 0xFF, 0xFE, 0x00 }, "BadBytes", wBad);
        var t4 = AIStateMachineAssetIO.TryLoadFromBytes(Array.Empty<byte>(), "EmptyBytes", wBad);
        var t5 = AIStateMachineAssetIO.TryLoadFromBytes(null!, "NullBytes", wBad);
        Check(throwOk && t1 == null && t2 == null && t3 == null && t4 == null && t5 == null && wBad.Count >= 5,
            "AIFSM 坏输入：FromJson 抛异常；TryFromJson/TryLoadFromBytes（非法 JSON/根非对象/坏 UTF-8/空/仅 BOM/null）返回 null + warning 不抛",
            $"warn={wBad.Count}");

        // BOM 容忍
        byte[] guardBytes = Encoding.UTF8.GetBytes(GuardJson);
        byte[] guardBom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(guardBytes).ToArray();
        var wBom = new List<string>();
        var bomM = AIStateMachineAssetIO.TryLoadFromBytes(guardBom, "Guard", wBom);
        var bomText = AIStateMachineAssetIO.FromJson(((char)0xFEFF) + GuardJson, "Guard");
        Check(bomM != null && bomM.InitialState == "Patrol" && wBom.Count == 0
              && bomText.InitialState == "Patrol",
            "AIFSM UTF-8 BOM：TryLoadFromBytes 跳过 BOM；FromJson 容忍 U+FEFF 开头",
            $"warn={wBom.Count}");

        // 文件往返 + 缺失文件
        string tmpDir = Path.Combine(Path.GetTempPath(), "stoneengine-ai-fsm-" + Guid.NewGuid().ToString("N"));
        string fsmFile = Path.Combine(tmpDir, "sub", "guard.aifsm");
        try
        {
            AIStateMachineAssetIO.SaveToFile(fsmFile, m, "SavedGuard");
            bool exists = File.Exists(fsmFile);
            var loaded = AIStateMachineAssetIO.LoadFromFile(fsmFile);
            bool fileOk = exists && loaded.Name == "SavedGuard" && loaded.InitialState == "Patrol"
                          && loaded.States.Count == 3 && loaded.Transitions.Count == 3;
            var wMiss = new List<string>();
            bool missThrows = Throws<FileNotFoundException>(() => AIStateMachineAssetIO.LoadFromFile(Path.Combine(tmpDir, "none.aifsm"), wMiss));
            Check(fileOk && missThrows, "AIFSM 文件：SaveToFile 自动建目录 / LoadFromFile 往返；缺失文件抛 FileNotFoundException",
                $"exists={exists} missThrows={missThrows}");
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
        }
    }

    // ======================================================================
    //  11b. .aifsm 可选布局字段 layout（第二轮 T11/T16）：模型 API / 往返 / 缺失 / 容错 / 运行语义不变
    // ======================================================================
    private static void SectionFsmLayout()
    {
        Console.WriteLine("--- ai: aifsm layout ---");

        // 11b.1 模型 API：AnyStateKey / 默认空 / Set·TryGet·Remove / 忽略非法 / 大小写敏感 / 整体赋值
        var lm = new AIStateMachine("LayoutModel", "A");
        lm.States.Add(new AIStateDefinition("A"));
        lm.States.Add(new AIStateDefinition("B"));
        bool layoutDefault = AIStateMachine.AnyStateKey == "*" && lm.Layout != null && lm.Layout.Count == 0
                             && !lm.TryGetLayout("A", out Vector2 lv0) && lv0 == Vector2.Zero && !lm.TryGetLayout("", out _)
                             && !lm.TryGetLayout(null!, out _);
        lm.SetLayout("A", 120f, 80f);
        lm.SetLayout("B", new Vector2(520f, 80f));
        lm.SetLayout("*", 0f, 0f);
        lm.SetLayout("Ghost", -123.456f, 7.25f);
        lm.SetLayout("A", 130f, 90f); // 覆盖
        lm.SetLayout("", 1f, 2f);
        lm.SetLayout(null!, 3f, 4f);
        lm.SetLayout("badNan", float.NaN, 1f);
        lm.SetLayout("badInf", 1f, float.PositiveInfinity);
        lm.SetLayout("badNegInf", float.NegativeInfinity, 1f);
        bool layoutSet = lm.Layout.Count == 4
                         && lm.TryGetLayout("A", out Vector2 lvA) && lvA == new Vector2(130f, 90f)
                         && lm.TryGetLayout("B", out Vector2 lvB) && lvB == new Vector2(520f, 80f)
                         && lm.TryGetLayout("*", out Vector2 lvAny) && lvAny == Vector2.Zero
                         && lm.TryGetLayout("Ghost", out Vector2 lvGhost) && lvGhost == new Vector2(-123.456f, 7.25f)
                         && lm.Layout["A"] == new Vector2(130f, 90f);
        // 键区分大小写（Ordinal）："a" 与 "A" 不同
        bool layoutCase = !lm.TryGetLayout("a", out _) && !lm.Layout.ContainsKey("a");
        lm.SetLayout("a", 1f, 2f);
        bool layoutCase2 = lm.TryGetLayout("a", out Vector2 lvLower) && lvLower == new Vector2(1f, 2f)
                           && lm.TryGetLayout("A", out Vector2 lvUpper) && lvUpper == new Vector2(130f, 90f);
        // Remove / 空键 no-op / 直接索引器
        lm.RemoveLayout("a");
        lm.RemoveLayout("missing");
        lm.RemoveLayout("");
        lm.RemoveLayout(null!);
        bool layoutRemove = !lm.TryGetLayout("a", out _) && lm.Layout.Count == 4;
        lm.Layout["Direct"] = new Vector2(11f, 22f);
        bool layoutDirect = lm.Layout["Direct"] == new Vector2(11f, 22f);
        // 整体赋值 + null 归一（归一后仍为 Ordinal）
        lm.Layout = new Dictionary<string, Vector2> { ["X"] = new Vector2(5f, 6f) };
        bool layoutAssign = lm.Layout.Count == 1 && lm.Layout["X"] == new Vector2(5f, 6f);
        lm.Layout = null!;
        bool layoutNull = lm.Layout != null && lm.Layout.Count == 0;
        lm.SetLayout("k", 1f, 2f);
        bool layoutNullOrdinal = !lm.TryGetLayout("K", out _) && lm.Layout.Count == 1;
        Check(layoutDefault && layoutSet && layoutCase && layoutCase2 && layoutRemove && layoutDirect && layoutAssign && layoutNull && layoutNullOrdinal,
            "AILAYOUT 模型 API：AnyStateKey=\"*\"/默认空；SetLayout 写入·覆盖·忽略空键与 NaN·Inf；TryGetLayout/RemoveLayout；键 Ordinal 区分大小写；Layout 整体赋值与 null 归一；索引器可写",
            $"count={lm.Layout.Count} case={layoutCase}/{layoutCase2} remove={layoutRemove} null={layoutNull}");

        // 11b.2 ToJson：空布局省略；顺序（非 "*" 序数升序，然后 "*"）；负坐标/小数/整数写法；紧凑模式；非有限/空键跳过
        var em = BuildGuardMachine();
        string noLayoutJson = AIStateMachineAssetIO.ToJson(em);
        bool emptyOmitted = !noLayoutJson.Contains("\"layout\"") && em.Layout.Count == 0;
        em.Layout[""] = new Vector2(1f, 2f);
        em.Layout["NaN"] = new Vector2(float.NaN, 3f);
        em.Layout["Inf"] = new Vector2(4f, float.PositiveInfinity);
        string invalidOnlyJson = AIStateMachineAssetIO.ToJson(em);
        bool invalidOnlyOmitted = !invalidOnlyJson.Contains("\"layout\"");
        em.Layout.Clear();

        var lm2 = BuildGuardMachine();
        lm2.SetLayout("Patrol", 120f, 80f);
        lm2.SetLayout("Chase", 520f, 80f);
        lm2.SetLayout("Attack", -100.5f, 40.25f);
        lm2.SetLayout("Ghost", 10f, 20f);
        lm2.SetLayout("*", 0f, 0f);
        lm2.Layout[""] = new Vector2(9f, 9f);      // 空键：写出时跳过
        lm2.Layout["Bad"] = new Vector2(float.NaN, 1f); // 非有限：写出时跳过
        string ljson = AIStateMachineAssetIO.ToJson(lm2);
        var layoutOrder = new List<string>();
        string layoutRaw = "-";
        bool layoutNumbersOk = false;
        bool layoutAfterTransitions = false;
        try
        {
            using var jd = JsonDocument.Parse(ljson);
            var rootEl = jd.RootElement;
            var propNames = rootEl.EnumerateObject().Select(p => p.Name).ToList();
            layoutAfterTransitions = propNames.Count >= 3 && propNames[^1] == "layout"
                                     && propNames.IndexOf("transitions") < propNames.IndexOf("layout");
            var arr = rootEl.GetProperty("layout");
            layoutRaw = arr.GetRawText();
            var items = new List<(string State, float X, float Y)>();
            foreach (var it in arr.EnumerateArray())
                items.Add((it.GetProperty("state").GetString() ?? "", it.GetProperty("x").GetSingle(), it.GetProperty("y").GetSingle()));
            layoutOrder = items.Select(i => i.State).ToList();
            layoutNumbersOk = items.Count == 5
                              && items[0] == ("Attack", -100.5f, 40.25f)
                              && items[1] == ("Chase", 520f, 80f)
                              && items[2] == ("Ghost", 10f, 20f)
                              && items[3] == ("Patrol", 120f, 80f)
                              && items[4] == ("*", 0f, 0f);
        }
        catch { }
        bool layoutOrderOk = layoutOrder.SequenceEqual(new[] { "Attack", "Chase", "Ghost", "Patrol", "*" });
        bool layoutIntegerStyle = ljson.Contains("\"x\": 520") || ljson.Contains("\"x\":520");
        bool layoutSkippedInvalid = !ljson.Contains("\"state\": \"Bad\"") && !ljson.Contains("\"state\": \"\"") && !ljson.Contains("NaN");
        string ljsonCompact = AIStateMachineAssetIO.ToJson(lm2, indented: false);
        bool compactLayoutOk = ljsonCompact.Contains("\"layout\":[") && ljsonCompact.Contains("{\"state\":\"Attack\",\"x\":-100.5,\"y\":40.25}")
                               && ljsonCompact.IndexOf("\"layout\"") > ljsonCompact.IndexOf("\"transitions\"");
        Check(emptyOmitted && invalidOnlyOmitted && layoutAfterTransitions && layoutOrderOk && layoutNumbersOk && layoutIntegerStyle && layoutSkippedInvalid && compactLayoutOk,
            "AILAYOUT ToJson：空/全无效布局省略 layout；有效项在 transitions 之后写出；非 \"*\" 按序数升序后 \"*\" 最后；负坐标/小数/整数(520) 正确；紧凑模式同样写出；空键/非有限项跳过",
            $"order=[{string.Join(",", layoutOrder)}] numbers={layoutNumbersOk} ints={layoutIntegerStyle} skipped={layoutSkippedInvalid} compact={compactLayoutOk}");

        // 11b.3 往返：ToJson→FromJson 无 warning、float 精度、未知状态保留、*、name 覆盖、Validate/运行语义不变
        lm2.SetLayout("Prec", 0.1f, -123.456f);
        lm2.Layout.Remove("Bad");
        lm2.Layout.Remove("");
        string rtJson = AIStateMachineAssetIO.ToJson(lm2, "RenamedLayout");
        var rtWarn = new List<string>();
        var rt = AIStateMachineAssetIO.FromJson(rtJson, "Fallback", rtWarn);
        bool rtOk = rtWarn.Count == 0 && rt.Name == "RenamedLayout" && rt.Layout.Count == 6
                    && rt.TryGetLayout("Patrol", out Vector2 rp) && rp == new Vector2(120f, 80f)
                    && rt.TryGetLayout("Chase", out Vector2 rc) && rc == new Vector2(520f, 80f)
                    && rt.TryGetLayout("Attack", out Vector2 ra) && ra == new Vector2(-100.5f, 40.25f)
                    && rt.TryGetLayout("Ghost", out Vector2 rg) && rg == new Vector2(10f, 20f)
                    && rt.TryGetLayout("*", out Vector2 rany) && rany == Vector2.Zero
                    && rt.TryGetLayout("Prec", out Vector2 rprec) && rprec == new Vector2(0.1f, -123.456f)
                    && rt.States.Count == 3 && rt.Transitions.Count == 3 && rt.Parameters.Count == 2
                    && rt.InitialState == "Patrol" && rt.Validate().Count == 0;
        Check(rtOk, "AILAYOUT 往返：ToJson→FromJson 无 warning；Layout 值精确（含 0.1f/-123.456f/-100.5f float 精度）；未知状态 Ghost 与 \"*\" 保留；name 覆盖保留 layout；Validate 0",
            $"warn={rtWarn.Count} count={rt.Layout.Count} validate={rt.Validate().Count}");

        // 运行语义与无布局版本完全一致：Tick/ForceState/Reset 序列逐步对比
        var plain = BuildGuardMachine();
        var withLayout = BuildGuardMachine();
        withLayout.SetLayout("Patrol", 120f, 80f);
        withLayout.SetLayout("*", 0f, 0f);
        withLayout.SetLayout("Ghost", 10f, 20f);
        var iPlain = new AIStateMachineInstance(plain);
        var iLayout = new AIStateMachineInstance(withLayout);
        bool sameRun = true;
        string runDetail = "-";
        void CompareStep(string tag)
        {
            if (iPlain.CurrentState != iLayout.CurrentState || iPlain.PreviousState != iLayout.PreviousState
                || iPlain.TransitionCount != iLayout.TransitionCount || iPlain.StateTime != iLayout.StateTime
                || iPlain.TotalTime != iLayout.TotalTime)
            {
                sameRun = false;
                runDetail = $"{tag}: plain={iPlain.CurrentState}/{iPlain.TransitionCount} layout={iLayout.CurrentState}/{iLayout.TransitionCount}";
            }
        }
        iPlain.Tick(0.1f); iLayout.Tick(0.1f); CompareStep("tick1");
        iPlain.SetParameter("targetVisible", true); iLayout.SetParameter("targetVisible", true);
        iPlain.Tick(0.1f); iLayout.Tick(0.1f); CompareStep("tick2");
        iPlain.SetParameter("targetDistance", 1.0f); iLayout.SetParameter("targetDistance", 1.0f);
        iPlain.Tick(0.1f); iLayout.Tick(0.1f); CompareStep("tick3");
        iPlain.ForceState("Patrol"); iLayout.ForceState("Patrol"); CompareStep("force");
        iPlain.Reset(); iLayout.Reset(); CompareStep("reset");
        iPlain.Tick(0.2f); iLayout.Tick(0.2f); CompareStep("tick4");
        bool layoutUntouched = withLayout.Layout.Count == 3 && withLayout.Layout["Patrol"] == new Vector2(120f, 80f)
                               && withLayout.Layout["*"] == Vector2.Zero && withLayout.Layout["Ghost"] == new Vector2(10f, 20f)
                               && plain.Layout.Count == 0;
        Check(sameRun && layoutUntouched,
            "AILAYOUT 运行语义不变：带 layout 与无 layout 的实例在 Tick/ForceState/Reset 全程 CurrentState/PreviousState/TransitionCount/计时逐项一致；Reset 不改 Layout",
            $"{runDetail} layoutCount={withLayout.Layout.Count}");

        // 11b.4 旧文件兼容：GuardJson 无 layout → 空、0 warning、重存不写、运行/校验不变；[] 与 null 无 warning
        var oldWarn = new List<string>();
        var oldLoaded = AIStateMachineAssetIO.FromJson(GuardJson, "Guard", oldWarn);
        bool oldOk = oldWarn.Count == 0 && oldLoaded.Layout.Count == 0 && !oldLoaded.TryGetLayout("Patrol", out _)
                     && oldLoaded.Validate().Count == 0
                     && !AIStateMachineAssetIO.ToJson(oldLoaded).Contains("\"layout\"");
        var instOld = new AIStateMachineInstance(oldLoaded);
        instOld.Tick(0.1f);
        bool oldRun1 = instOld.CurrentState == "Patrol";
        instOld.SetParameter("targetVisible", true);
        instOld.Tick(0.1f);
        bool oldRun2 = instOld.CurrentState == "Chase" && instOld.TransitionCount == 1;
        instOld.SetParameter("targetDistance", 1f);
        instOld.Tick(0.1f);
        bool oldRun3 = instOld.CurrentState == "Attack" && instOld.TransitionCount == 2;
        instOld.ForceState("Patrol");
        instOld.Reset();
        bool oldRun4 = instOld.CurrentState == "Patrol" && instOld.TransitionCount == 0 && oldLoaded.Layout.Count == 0;
        Check(oldOk && oldRun1 && oldRun2 && oldRun3 && oldRun4,
            "AILAYOUT 旧文件兼容：无 layout 的 .aifsm → Layout 空、0 warning、Validate 0、重存不含 layout；Tick/ForceState/Reset 运行语义保持",
            $"warn={oldWarn.Count} state={instOld.CurrentState}");

        var emptyArrWarn = new List<string>();
        var emptyArr = AIStateMachineAssetIO.FromJson(GuardJson.Replace("\"transitions\"", "\"layout\": [], \"transitions\""), "G", emptyArrWarn);
        var nullArrWarn = new List<string>();
        var nullArr = AIStateMachineAssetIO.FromJson(GuardJson.Replace("\"transitions\"", "\"layout\": null, \"transitions\""), "G", nullArrWarn);
        Check(emptyArr.Layout.Count == 0 && emptyArrWarn.Count == 0 && nullArr.Layout.Count == 0 && nullArrWarn.Count == 0
              && emptyArr.Transitions.Count == 3 && nullArr.Transitions.Count == 3,
            "AILAYOUT 空布局：\"layout\": [] 与 \"layout\": null ⇒ 空布局、0 warning、不影响其余字段",
            $"[]warn={emptyArrWarn.Count} nullwarn={nullArrWarn.Count}");

        // 11b.5 容错：非数组 warning；混合非法数组逐项 warning+跳过、重复保留先出现者、其余字段照常
        var nonArrWarn = new List<string>();
        var nonArr = AIStateMachineAssetIO.FromJson(GuardJson.Replace("\"transitions\"", "\"layout\": {\"Patrol\":{\"x\":1,\"y\":2}}, \"transitions\""), "G", nonArrWarn);
        bool nonArrOk = nonArr.Layout.Count == 0 && nonArrWarn.Count == 1 && nonArrWarn[0].Contains("layout") && nonArrWarn[0].Contains("不是数组")
                        && nonArr.Transitions.Count == 3 && nonArr.Validate().Count == 0;
        Check(nonArrOk, "AILAYOUT 容错：layout 非数组 ⇒ 1 条 warning（含 layout/不是数组）、忽略布局、其余字段照常、Validate 0",
            $"warn={nonArrWarn.Count} [{(nonArrWarn.Count > 0 ? nonArrWarn[0] : "-")}]");

        string mixedLayout = "{\"format\":1,\"name\":\"Mixed\",\"initialState\":\"Patrol\",\"states\":[{\"name\":\"Patrol\"},{\"name\":\"Chase\"},{\"name\":\"Attack\"}]," +
            "\"transitions\":[{\"from\":\"Patrol\",\"to\":\"Chase\",\"conditions\":[]}]," +
            "\"layout\":[" +
            "{\"state\":\"Patrol\",\"x\":120,\"y\":80}," +
            "{\"state\":\"Chase\",\"x\":520,\"y\":80}," +
            "{\"state\":\"Patrol\",\"x\":999,\"y\":999}," +
            "\"not-an-object\"," +
            "{\"x\":1,\"y\":2}," +
            "{\"state\":\"\",\"x\":1,\"y\":2}," +
            "{\"state\":123,\"x\":1,\"y\":2}," +
            "{\"state\":\"NoX\",\"y\":2}," +
            "{\"state\":\"NoY\",\"x\":2}," +
            "{\"state\":\"StrX\",\"x\":\"1\",\"y\":2}," +
            "{\"state\":\"BigX\",\"x\":1e40,\"y\":2}," +
            "{\"state\":\"BigY\",\"x\":2,\"y\":1e400}," +
            "{\"state\":\"*\",\"x\":0,\"y\":0}," +
            "{\"state\":\"Ghost\",\"x\":-5.5,\"y\":7.25}" +
            "]}";
        var mixWarn = new List<string>();
        var mix = AIStateMachineAssetIO.FromJson(mixedLayout, "Mixed", mixWarn);
        bool mixOk = mix.Layout.Count == 4
                     && mix.TryGetLayout("Patrol", out Vector2 mp) && mp == new Vector2(120f, 80f)
                     && mix.TryGetLayout("Chase", out Vector2 mc) && mc == new Vector2(520f, 80f)
                     && mix.TryGetLayout("*", out Vector2 ma) && ma == Vector2.Zero
                     && mix.TryGetLayout("Ghost", out Vector2 mg) && mg == new Vector2(-5.5f, 7.25f)
                     && !mix.TryGetLayout("NoX", out _) && !mix.TryGetLayout("NoY", out _)
                     && !mix.TryGetLayout("StrX", out _) && !mix.TryGetLayout("BigX", out _) && !mix.TryGetLayout("BigY", out _)
                     && mix.States.Count == 3 && mix.Transitions.Count == 1 && mix.InitialState == "Patrol"
                     && mix.Validate().Count == 0
                     && mixWarn.Count == 10
                     && mixWarn.Count(w => w.Contains("重复")) == 1
                     && mixWarn.Count(w => w.Contains("不是对象")) == 1
                     && mixWarn.Count(w => w.Contains("缺少有效的 state")) == 3
                     && mixWarn.Count(w => w.Contains("x 无效")) == 3
                     && mixWarn.Count(w => w.Contains("y 无效")) == 2;
        Check(mixOk, "AILAYOUT 容错（混合非法数组）：重复 state 保留先出现者；非对象/缺·空·非字符串 state/缺 x·y/非数字 x/1e40·1e400 溢出 x·y ⇒ 逐项 1 warning 并跳过；有效项与 \"*\"、未知 Ghost 保留；其余字段/Validate 正常",
            $"count={mix.Layout.Count} warn={mixWarn.Count}（重复={mixWarn.Count(w => w.Contains("重复"))} 非对象={mixWarn.Count(w => w.Contains("不是对象"))} 缺state={mixWarn.Count(w => w.Contains("缺少有效的 state"))} x={mixWarn.Count(w => w.Contains("x 无效"))} y={mixWarn.Count(w => w.Contains("y 无效"))}）");

        // 未知状态布局不增 Validate 问题（即使 state 不存在）
        var unkLayout = BuildGuardMachine();
        unkLayout.SetLayout("Ghost", 1f, 2f);
        unkLayout.SetLayout("*", 3f, 4f);
        unkLayout.SetLayout("DeletedState", 5f, 6f);
        Check(unkLayout.Validate().Count == 0 && unkLayout.Layout.Count == 3,
            "AILAYOUT 不参与 Validate：未知/已删除状态与 \"*\" 的布局保留且不产生校验问题", $"validate={unkLayout.Validate().Count} count={unkLayout.Layout.Count}");

        // 11b.6 文件 / BOM 字节 / TryFromJson
        string tmpDir = Path.Combine(Path.GetTempPath(), "stoneengine-ai-layout-" + Guid.NewGuid().ToString("N"));
        string fsmFile = Path.Combine(tmpDir, "sub", "layout.aifsm");
        try
        {
            AIStateMachineAssetIO.SaveToFile(fsmFile, lm2, "LayoutFile");
            var fw = new List<string>();
            var fl = AIStateMachineAssetIO.LoadFromFile(fsmFile, fw);
            bool fileOk = fl.Name == "LayoutFile" && fl.Layout.Count == 6 && fw.Count == 0
                          && fl.TryGetLayout("Patrol", out Vector2 fp) && fp == new Vector2(120f, 80f)
                          && fl.TryGetLayout("Ghost", out Vector2 fg) && fg == new Vector2(10f, 20f)
                          && fl.TryGetLayout("*", out Vector2 fa) && fa == Vector2.Zero
                          && fl.TryGetLayout("Prec", out Vector2 fpr) && fpr == new Vector2(0.1f, -123.456f);
            byte[] layoutBytes = Encoding.UTF8.GetBytes(AIStateMachineAssetIO.ToJson(lm2, "BomLayout"));
            byte[] bomLayout = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(layoutBytes).ToArray();
            var bw = new List<string>();
            var bl = AIStateMachineAssetIO.TryLoadFromBytes(bomLayout, "BomLayout", bw);
            bool bomOk = bl != null && bw.Count == 0 && bl.Layout.Count == 6
                         && bl.TryGetLayout("Attack", out Vector2 ba) && ba == new Vector2(-100.5f, 40.25f)
                         && bl.TryGetLayout("*", out Vector2 bany) && bany == Vector2.Zero;
            var tw = new List<string>();
            var tryM = AIStateMachineAssetIO.TryFromJson(rtJson, "TryFallback", tw);
            bool tryOk = tryM != null && tw.Count == 0 && tryM.Layout.Count == 6
                         && tryM.TryGetLayout("Prec", out Vector2 tp) && tp == new Vector2(0.1f, -123.456f);
            Check(fileOk && bomOk && tryOk, "AILAYOUT 文件/BOM/TryFromJson：SaveToFile→LoadFromFile、UTF-8 BOM 字节 TryLoadFromBytes、TryFromJson 均保留布局且 0 warning",
                $"file={fileOk} bom={bomOk} try={tryOk}");
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
        }
    }

    // ======================================================================
    //  12. BehaviorTree
    // ======================================================================
    private static void SectionBehaviorTree()
    {
        Console.WriteLine("--- ai: behavior tree ---");

        // 12.1 BTCondition / BTAction / 黑板 + 上下文
        var btBoard = new Blackboard();
        btBoard.Set("hp", 30);
        var condNode = new BTCondition("lowHp", b => b.GetInt("hp") < 50);
        var ctx = new BTContext(btBoard, 0.1f, "user");
        bool condOk = condNode.Tick(ctx) == BTStatus.Success
                      && new BTCondition(b => b.GetInt("hp") > 50).Tick(ctx) == BTStatus.Failure
                      && new BTCondition(_ => true) { Predicate = null }.Tick(ctx) == BTStatus.Failure
                      && Throws<ArgumentNullException>(() => new BTCondition(null!));
        bool actionOk = new BTAction(c => { c.Blackboard.Set("ran", true); return BTStatus.Running; }).Tick(ctx) == BTStatus.Running
                        && btBoard.GetBool("ran")
                        && new BTAction(c => c.UserData is string s && s == "user" ? BTStatus.Success : BTStatus.Failure).Tick(ctx) == BTStatus.Success
                        && new BTAction(c => c.DeltaTime > 0.05f ? BTStatus.Success : BTStatus.Failure).Tick(ctx) == BTStatus.Success
                        && new BTAction(_ => BTStatus.Success) { Action = null }.Tick(ctx) == BTStatus.Failure
                        && Throws<ArgumentNullException>(() => new BTAction(null!));
        Check(condOk && actionOk, "BT Condition/Action：读黑板/上下文（Blackboard/DeltaTime/UserData）；null 回调 ⇒ Failure",
            $"cond={condOk} action={actionOk}");

        // 12.2 Selector：顺序、Running 记忆、成功后回第一个、空=Failure
        int selCallsA = 0, selCallsB = 0;
        var selRunFirst = true;
        var sel = new BTSelector(
            new BTAction(_ => { selCallsA++; return BTStatus.Failure; }),
            new BTAction(_ => { selCallsB++; return selRunFirst ? BTStatus.Running : BTStatus.Success; }));
        BTStatus s1 = sel.Tick(ctx);
        bool selRunning = s1 == BTStatus.Running && selCallsA == 1 && selCallsB == 1;
        selRunFirst = false;
        BTStatus s2 = sel.Tick(ctx);
        bool selResume = s2 == BTStatus.Success && selCallsA == 1 && selCallsB == 2;
        BTStatus s3 = sel.Tick(ctx);
        bool selRestart = s3 == BTStatus.Success && selCallsA == 2 && selCallsB == 3;
        bool selEmpty = new BTSelector().Tick(ctx) == BTStatus.Failure;
        bool selAllFail = new BTSelector(new BTAction(_ => BTStatus.Failure), new BTAction(_ => BTStatus.Failure)).Tick(ctx) == BTStatus.Failure;
        Check(selRunning && selResume && selRestart && selEmpty && selAllFail,
            "BT Selector：顺序执行；Running 记住子节点且下帧从它继续（不重跑前面）；成功后下次从头；全部失败/空 ⇒ Failure",
            $"callsA={selCallsA} callsB={selCallsB}");

        // 12.3 Sequence：顺序、Failure 短路、Running 记忆、空=Success
        int seqCalls1 = 0, seqCalls2 = 0, seqCalls3 = 0;
        var seqRunSecond = true;
        var seq = new BTSequence(
            new BTAction(_ => { seqCalls1++; return BTStatus.Success; }),
            new BTAction(_ => { seqCalls2++; return seqRunSecond ? BTStatus.Running : BTStatus.Success; }),
            new BTAction(_ => { seqCalls3++; return BTStatus.Success; }));
        BTStatus q1 = seq.Tick(ctx);
        bool seqRunning = q1 == BTStatus.Running && seqCalls1 == 1 && seqCalls2 == 1 && seqCalls3 == 0;
        seqRunSecond = false;
        BTStatus q2 = seq.Tick(ctx);
        bool seqResume = q2 == BTStatus.Success && seqCalls1 == 1 && seqCalls2 == 2 && seqCalls3 == 1;
        BTStatus q3 = seq.Tick(ctx);
        bool seqRestart = q3 == BTStatus.Success && seqCalls1 == 2 && seqCalls2 == 3 && seqCalls3 == 2;
        int failAfter = 0;
        var seqFail = new BTSequence(
            new BTAction(_ => BTStatus.Success),
            new BTAction(_ => BTStatus.Failure),
            new BTAction(_ => { failAfter++; return BTStatus.Success; }));
        bool seqShortCircuit = seqFail.Tick(ctx) == BTStatus.Failure && failAfter == 0;
        bool seqEmpty = new BTSequence().Tick(ctx) == BTStatus.Success;
        Check(seqRunning && seqResume && seqRestart && seqShortCircuit && seqEmpty,
            "BT Sequence：顺序执行；Failure 短路（后续不执行）；Running 记住子节点下帧继续；全成功/空 ⇒ Success",
            $"calls={seqCalls1},{seqCalls2},{seqCalls3} failAfter={failAfter}");

        // 12.4 Inverter
        var invOk = new BTInverter(new BTAction(_ => BTStatus.Success)).Tick(ctx) == BTStatus.Failure
                    && new BTInverter(new BTAction(_ => BTStatus.Failure)).Tick(ctx) == BTStatus.Success
                    && new BTInverter(new BTAction(_ => BTStatus.Running)).Tick(ctx) == BTStatus.Running
                    && new BTInverter().Tick(ctx) == BTStatus.Failure;
        Check(invOk, "BT Inverter：Success↔Failure 互换；Running 原样；无子节点 Failure", "-");

        // 12.5 Repeat：有限次数、成功后重置子节点、无限循环、Running/Failure 透传
        int repCount = 0;
        var repChild = new BTAction(_ => { repCount++; return BTStatus.Success; });
        var rep3 = new BTRepeat(repChild, 3);
        BTStatus r1 = rep3.Tick(ctx);
        BTStatus r2 = rep3.Tick(ctx);
        BTStatus r3 = rep3.Tick(ctx);
        bool rep3Ok = r1 == BTStatus.Running && r2 == BTStatus.Running && r3 == BTStatus.Success && repCount == 3;
        int rep4Count = 0;
        var rep2 = new BTRepeat(new BTAction(_ => { rep4Count++; return BTStatus.Success; }), 2);
        BTStatus a1 = rep2.Tick(ctx);
        BTStatus a2 = rep2.Tick(ctx);
        BTStatus a3 = rep2.Tick(ctx);
        BTStatus a4 = rep2.Tick(ctx);
        bool repRestart = a1 == BTStatus.Running && a2 == BTStatus.Success && a3 == BTStatus.Running && a4 == BTStatus.Success && rep4Count == 4;
        int infCount = 0;
        var infRep = new BTRepeat(new BTAction(_ => { infCount++; return BTStatus.Success; }), 0);
        bool infOk = infRep.Tick(ctx) == BTStatus.Running && infRep.Tick(ctx) == BTStatus.Running
                     && infRep.Tick(ctx) == BTStatus.Running && infCount == 3;
        bool repRun = new BTRepeat(new BTAction(_ => BTStatus.Running), 2).Tick(ctx) == BTStatus.Running;
        bool repFail = new BTRepeat(new BTAction(_ => BTStatus.Failure), 3).Tick(ctx) == BTStatus.Failure;
        bool repNone = new BTRepeat().Tick(ctx) == BTStatus.Failure;
        var waitChild = new BTWait(0.1f);
        var repWait = new BTRepeat(waitChild, 2);
        var wctx = new BTContext(btBoard, 0.1f);
        BTStatus w1 = repWait.Tick(wctx);
        BTStatus w2 = repWait.Tick(wctx);
        bool repWaitOk = w1 == BTStatus.Running && w2 == BTStatus.Success;
        Check(rep3Ok && repRestart && infOk && repRun && repFail && repNone && repWaitOk,
            "BT Repeat：Count>0 成功计数达次返回 Success 且可重新计数；Count=0 无限（Success→Running）；Running/Failure 透传；无子节点 Failure；成功节点被 Reset",
            $"rep3={r1},{r2},{r3} inf={infCount} wait={w1},{w2}");

        // 12.6 Wait：跨帧累计、达到后 Success 并清零、<=0 立即 Success、Reset 清零
        var wait = new BTWait(0.25f);
        var wc = new BTContext(btBoard, 0.1f);
        BTStatus w1s = wait.Tick(wc);
        BTStatus w2s = wait.Tick(wc);
        BTStatus w3s = wait.Tick(wc);
        BTStatus w4s = wait.Tick(wc);
        wait.Reset();
        BTStatus w5s = wait.Tick(wc);
        bool waitOk = w1s == BTStatus.Running && w2s == BTStatus.Running && w3s == BTStatus.Success
                      && w4s == BTStatus.Running && w5s == BTStatus.Running
                      && new BTWait(0f).Tick(wc) == BTStatus.Success
                      && new BTWait(-1f).Tick(wc) == BTStatus.Success
                      && new BTWait(float.NaN).Tick(wc) == BTStatus.Success;
        Check(waitOk, "BT Wait：跨帧累计 DeltaTime 达到 Seconds ⇒ Success 并清零；<=0/NaN 立即 Success；Reset 清零",
            $"seq={w1s},{w2s},{w3s},{w4s} afterReset={w5s}");

        // 12.7 BehaviorTree / BehaviorTreeInstance
        var tree = new BehaviorTree("T", new BTSequence(
            new BTCondition(b => b.GetBool("go")),
            new BTAction(c => { c.Blackboard.Set("done", true); return BTStatus.Success; })));
        var treeBoard = new Blackboard();
        var btInst = new BehaviorTreeInstance(tree, treeBoard);
        BTStatus t0 = btInst.Tick(0.1f);
        bool treeFail = t0 == BTStatus.Failure && !treeBoard.Has("done");
        treeBoard.Set("go", true);
        btInst.UserData = 123;
        BTStatus t1 = btInst.Tick(0.2f);
        bool treeOk = t1 == BTStatus.Success && treeBoard.GetBool("done")
                      && btInst.Tree == tree && btInst.Blackboard == treeBoard
                      && Near(btInst.DeltaTime, 0.2f) && Near(btInst.Context.DeltaTime, 0.2f)
                      && btInst.Context.Blackboard == treeBoard && btInst.Context.UserData is int u && u == 123;
        bool emptyTree = new BehaviorTree().Tick(new BTContext()) == BTStatus.Failure;
        var btInst2 = new BehaviorTreeInstance();
        bool emptyInst = btInst2.Tick(0.1f) == BTStatus.Failure && btInst2.Blackboard != null;
        var waitTree = new BehaviorTree(new BTWait(0.3f));
        var waitInst = new BehaviorTreeInstance(waitTree);
        BTStatus wt1 = waitInst.Tick(0.2f);
        waitInst.Reset();
        BTStatus wt2 = waitInst.Tick(0.2f);
        waitInst.UserData = "x";
        waitInst.Tick(0.1f);
        bool resetOk = wt1 == BTStatus.Running && wt2 == BTStatus.Running && Near(waitInst.DeltaTime, 0.1f);
        Check(treeFail && treeOk && emptyTree && emptyInst && resetOk,
            "BT BehaviorTree/Instance：条件+动作+黑板；UserData/DeltaTime 同步到上下文；无 Root ⇒ Failure；Reset 清零跨帧状态（Wait 重新计时）",
            $"fail={treeFail} ok={treeOk} reset={resetOk}");
    }


    // ======================================================================
    //  13. 组件：元数据 / 扫描 / ChaseAgentComponent 运行态 / AIStateMachineComponent 生命周期
    // ======================================================================
    private static void SectionComponentsAndRegistry()
    {
        Console.WriteLine("--- ai: components & registry ---");

        // 13.1 ChaseAgentComponent 元数据与默认值
        var chaseType = typeof(ChaseAgentComponent);
        bool chaseMeta = HasSceneProp(chaseType, nameof(ChaseAgentComponent.NavGridAsset), ScenePropertyAssetType.NavGrid)
                         && AllSceneProps(chaseType, "AI 追击",
                             nameof(ChaseAgentComponent.NavGridAsset), nameof(ChaseAgentComponent.TargetNodeName),
                             nameof(ChaseAgentComponent.TargetTag), nameof(ChaseAgentComponent.MaxSpeed),
                             nameof(ChaseAgentComponent.Acceleration), nameof(ChaseAgentComponent.StopDistance),
                             nameof(ChaseAgentComponent.DirectChaseRange), nameof(ChaseAgentComponent.RepathInterval),
                             nameof(ChaseAgentComponent.RequireLineOfSightForDirect), nameof(ChaseAgentComponent.UseDirectChase),
                             nameof(ChaseAgentComponent.MoveTransform))
                         && RangedProps(chaseType, nameof(ChaseAgentComponent.MaxSpeed), nameof(ChaseAgentComponent.Acceleration),
                             nameof(ChaseAgentComponent.StopDistance), nameof(ChaseAgentComponent.DirectChaseRange),
                             nameof(ChaseAgentComponent.RepathInterval));
        var chaseNew = new ChaseAgentComponent();
        bool chaseDefaults = chaseNew.NavGridAsset == string.Empty && chaseNew.TargetNodeName == string.Empty
                             && chaseNew.TargetTag == string.Empty
                             && Near(chaseNew.MaxSpeed, 120f) && Near(chaseNew.Acceleration, 600f)
                             && Near(chaseNew.StopDistance, 8f) && Near(chaseNew.DirectChaseRange, 160f)
                             && Near(chaseNew.RepathInterval, 0.35f) && chaseNew.RequireLineOfSightForDirect
                             && chaseNew.UseDirectChase && chaseNew.MoveTransform
                             && chaseNew.Grid == null && chaseNew.TargetNode == null && chaseNew.Agent != null
                             && chaseNew.Mode == ChaseMode.Idle && chaseNew.CurrentPath == null
                             && chaseNew.ResolvedTarget == null && chaseNew.LastStep.Mode == ChaseMode.Idle
                             && chaseNew.Agent.Settings != null
                             && ScenePropertyReflection.GetProperties(chaseType).Any(p => p.Name == nameof(ChaseAgentComponent.NavGridAsset)
                                 && p.AssetType == ScenePropertyAssetType.NavGrid && p.CanReadEffective && p.CanWriteEffective);
        Check(chaseMeta && chaseDefaults,
            "COMP ChaseAgentComponent：11 项 [SceneProperty]（Category=AI 追击、Label 非空、数值 Min<Max/Step>0、NavGridAsset AssetType=NavGrid）；默认值与空运行态",
            $"meta={chaseMeta} defaults={chaseDefaults}");

        // 13.2 AIStateMachineComponent 元数据与默认值
        var fsmType = typeof(AIStateMachineComponent);
        bool fsmMeta = HasSceneProp(fsmType, nameof(AIStateMachineComponent.StateMachineAsset), ScenePropertyAssetType.AIStateMachine)
                       && AllSceneProps(fsmType, "AI 状态机", nameof(AIStateMachineComponent.StateMachineAsset), nameof(AIStateMachineComponent.AutoTick))
                       && ScenePropertyReflection.GetProperties(fsmType).Any(p => p.Name == nameof(AIStateMachineComponent.StateMachineAsset)
                           && p.AssetType == ScenePropertyAssetType.AIStateMachine);
        var fsmNew = new AIStateMachineComponent();
        bool fsmDefaults = fsmNew.StateMachineAsset == string.Empty && fsmNew.AutoTick
                           && fsmNew.StateMachine == null && fsmNew.Instance == null
                           && fsmNew.CurrentState == string.Empty && fsmNew.Blackboard == null;
        Check(fsmMeta && fsmDefaults,
            "COMP AIStateMachineComponent：StateMachineAsset(AssetType=AIStateMachine)+AutoTick 均 [SceneProperty](Category=AI 状态机)；默认 AutoTick=true、无资产 Instance=null",
            $"meta={fsmMeta} defaults={fsmDefaults}");

        // 13.3 SceneComponentRegistry 扫描 AI 程序集
        var reg = new SceneComponentRegistry();
        int scanned = reg.ScanAssembly(typeof(AISystemInitializer).Assembly);
        bool regOk = scanned >= 3
                     && reg.Resolve(typeof(ChaseAgentComponent).FullName!) == typeof(ChaseAgentComponent)
                     && reg.Resolve(typeof(AIPerceptionComponent).FullName!) == typeof(AIPerceptionComponent)
                     && reg.Resolve(typeof(AIStateMachineComponent).FullName!) == typeof(AIStateMachineComponent)
                     && reg.Resolve(typeof(AISystem).FullName!) == null
                     && reg.Resolve(typeof(AISystemInitializer).FullName!) == null
                     && reg.Create(typeof(ChaseAgentComponent).FullName!) is ChaseAgentComponent
                     && reg.Create(typeof(AIPerceptionComponent).FullName!) is AIPerceptionComponent
                     && reg.Create(typeof(AIStateMachineComponent).FullName!) is AIStateMachineComponent;
        Check(regOk, "COMP SceneComponentRegistry：扫描 StoneEngine.AI 程序集可解析 3 个 AI 组件（按类型全名）并可 Create；AISystem/Initializer 不误注册",
            $"scanned={scanned}");

        // 13.4 ChaseAgentComponent 运行态（显式 TargetNode，节点无需入场景）
        var enemy = new Node("Enemy");
        enemy.Transform.SetPosition2D(new Vector2(0f, 0f));
        var prey = new Node("Prey");
        prey.Transform.SetPosition2D(new Vector2(200f, 0f));
        var chase = enemy.AddComponent<ChaseAgentComponent>();
        chase.Enabled = true;
        chase.TargetNode = prey;
        StepComp(chase, Dt);
        bool chaseFirst = chase.ResolvedTarget == prey && chase.Mode == ChaseMode.Direct && chase.LastStep.Mode == ChaseMode.Direct
                          && chase.Agent.Position == enemy.Transform.GetWorldPosition2D()
                          && chase.LastStep.Position == chase.Agent.Position
                          && enemy.Transform.GetWorldPosition2D().X > 0f
                          && Near(chase.LastStep.TargetPosition.X, 200f) && Near(chase.LastStep.TargetPosition.Y, 0f);
        bool invariant = true;
        ChaseStep chaseStep = chase.LastStep;
        int chaseSteps = 0;
        for (; chaseSteps < 600; chaseSteps++)
        {
            StepComp(chase, Dt);
            chaseStep = chase.LastStep;
            Vector2 nodeWorld = enemy.Transform.GetWorldPosition2D();
            if (chase.Agent.Position != nodeWorld || chase.LastStep.Position != nodeWorld) { invariant = false; break; }
            if (chase.ResolvedTarget != prey) { invariant = false; break; }
            if (chase.Mode == ChaseMode.Arrived) break;
        }
        Vector2 enemyWorld = enemy.Transform.GetWorldPosition2D();
        float arriveDist = Vector2.Distance(enemyWorld, prey.Transform.GetWorldPosition2D());
        bool chaseArrived = chaseSteps < 600 && chase.Mode == ChaseMode.Arrived && chaseStep.Mode == ChaseMode.Arrived
                            && arriveDist <= 8f + 0.02f && chase.Agent.Velocity == Vector2.Zero
                            && chase.Agent.CurrentPath == null && invariant
                            && enemyWorld.X > 190f && chase.Agent.Position == enemyWorld
                            && chase.ResolvedTarget == prey && chase.Agent.LastKnownTargetPosition == prey.Transform.GetWorldPosition2D();
        Check(chaseFirst && chaseArrived,
            "COMP ChaseAgentComponent：显式 TargetNode ⇒ 解析/直接追击/写回 Transform（根节点世界位移）→ Arrived；每帧 Agent.Position==节点世界坐标；初始 Enabled 自动初始化",
            $"steps={chaseSteps} dist={arriveDist:0.###} pos={Fmt(enemyWorld)} invariant={invariant} enabled={chase.Enabled}");

        // Enabled=false：不动、不更新 LastStep
        Vector2 frozenPos = enemy.Transform.GetWorldPosition2D();
        ChaseStep frozenStep = chase.LastStep;
        chase.Enabled = false;
        for (int i = 0; i < 30; i++) StepComp(chase, Dt);
        bool frozen = enemy.Transform.GetWorldPosition2D() == frozenPos && chase.LastStep.Mode == frozenStep.Mode
                      && chase.LastStep.Position == frozenStep.Position && chase.Agent.Velocity == Vector2.Zero;
        chase.Enabled = true;
        Check(frozen, "COMP ChaseAgentComponent Enabled=false：节点不动/Agent 不更新/LastStep 不变", $"pos={Fmt(enemy.Transform.GetWorldPosition2D())}");

        // 无目标：ResolvedTarget=null、Agent.Reset → Idle、速度清零、原地不动
        chase.TargetNode = null;
        StepComp(chase, Dt);
        bool idleOk = chase.ResolvedTarget == null && chase.Mode == ChaseMode.Idle && chase.LastStep.Mode == ChaseMode.Idle
                      && chase.Agent.Velocity == Vector2.Zero && chase.Agent.CurrentPath == null && chase.Agent.RepathCount == 0
                      && chase.LastStep.TargetPosition == enemy.Transform.GetWorldPosition2D()
                      && chase.LastStep.DistanceToTarget == 0f && !chase.LastStep.HasLineOfSight
                      && enemy.Transform.GetWorldPosition2D() == frozenPos;
        Check(idleOk, "COMP ChaseAgentComponent 无目标：ResolvedTarget=null / Agent.Reset→Idle / 速度清零 / 路径清空 / 不移动 / LastStep 上报 Idle",
            $"mode={chase.Mode} pos={Fmt(enemy.Transform.GetWorldPosition2D())}");

        // MoveTransform=false：节点不动、Agent 仍模拟（Velocity 非零）、Agent.Position 仍==节点世界坐标
        var ghost = new Node("Ghost");
        ghost.Transform.SetPosition2D(new Vector2(0f, 0f));
        var ghostTarget = new Node("GhostTarget");
        ghostTarget.Transform.SetPosition2D(new Vector2(100f, 0f));
        var ghostComp = ghost.AddComponent<ChaseAgentComponent>();
        ghostComp.Enabled = true;
        ghostComp.MoveTransform = false;
        ghostComp.TargetNode = ghostTarget;
        for (int i = 0; i < 30; i++) StepComp(ghostComp, Dt);
        bool moveOffOk = ghost.Transform.GetWorldPosition2D() == Vector2.Zero
                         && ghostComp.Mode == ChaseMode.Direct
                         && ghostComp.Agent.Velocity.Length() > 1f
                         && ghostComp.Agent.Position == ghost.Transform.GetWorldPosition2D()
                         && ghostComp.LastStep.Mode == ChaseMode.Direct && ghostComp.LastStep.Velocity.Length() > 1f;
        Check(moveOffOk, "COMP ChaseAgentComponent MoveTransform=false：节点不动但 Agent 模拟（Velocity 非零）、每次 Update 后 Agent.Position==节点世界坐标",
            $"vel={ghostComp.Agent.Velocity.Length():0.##} mode={ghostComp.Mode}");

        // 父变换：根世界位移需换算成本地位移写回（父节点旋转 90°）
        var parent = new Node("Parent");
        parent.Transform.SetPosition2D(new Vector2(0f, 0f));
        parent.Transform.SetRotation2D(MathF.PI / 2f);
        var child = new Node("Child");
        parent.AddChild(child);
        var childTarget = new Node("ChildTarget");
        childTarget.Transform.SetPosition2D(new Vector2(0f, 150f));
        var childComp = child.AddComponent<ChaseAgentComponent>();
        childComp.Enabled = true;
        childComp.TargetNode = childTarget;
        StepComp(childComp, Dt);
        Vector2 childWorld = child.Transform.GetWorldPosition2D();
        Vector2 childLocal = child.Transform.GetPosition2D();
        bool parentOk = childWorld.Y > 0.1f && MathF.Abs(childWorld.X) < 0.01f
                        && childLocal.Length() > 0.1f && MathF.Abs(childLocal.Y) < 0.01f
                        && childComp.Agent.Position == childWorld
                        && NearV(childComp.LastStep.Position, childWorld)
                        && parent.Transform.GetWorldPosition2D() == Vector2.Zero
                        && childComp.Mode == ChaseMode.Direct;
        Check(parentOk, "COMP ChaseAgentComponent 父变换：父旋转 90° ⇒ 世界位移换算本地增量（本地位移沿本地 X、世界沿 +Y）；父节点不动；Agent.Position==子节点世界坐标",
            $"world={Fmt(childWorld)} local={Fmt(childLocal)}");

        // 13.5 AIStateMachineComponent 生命周期
        var guard = BuildGuardMachine();
        var fcomp = new AIStateMachineComponent();
        // 无资产时安全 no-op
        fcomp.ForceState("Chase");
        fcomp.SetParameter("p", 1);
        fcomp.ResetStateMachine();
        StepComp(fcomp, Dt);
        bool noAssetOk = fcomp.Instance == null && fcomp.StateMachine == null && fcomp.CurrentState == ""
                         && fcomp.Blackboard == null && fcomp.StateMachineAsset == "";
        var fevents = new List<(string From, string To)>();
        fcomp.StateChanged += (f, t) => fevents.Add((f, t));
        fcomp.LoadAsset(guard, "ai/guard.aifsm");
        bool loadOk = fcomp.StateMachine == guard && fcomp.Instance != null && fcomp.Instance.Machine == guard
                      && fcomp.CurrentState == "Patrol" && fcomp.StateMachineAsset == "ai/guard.aifsm"
                      && fcomp.Blackboard != null && fcomp.Blackboard.GetBool("targetVisible") == false
                      && fcomp.Instance.TransitionCount == 0 && fevents.Count == 0;
        // AutoTick=true（默认）：每帧 Tick
        fcomp.SetParameter("targetVisible", true);
        StepComp(fcomp, 0.1f);
        bool autoTickOk = fcomp.CurrentState == "Chase" && fcomp.Instance!.TransitionCount == 1
                          && fevents.Count == 1 && fevents[0] == ("Patrol", "Chase");
        // AutoTick=false：不自动 Tick；改回 true 后恢复
        fcomp.AutoTick = false;
        fcomp.SetParameter("targetDistance", 1f);
        StepComp(fcomp, 0.1f);
        bool noAuto = fcomp.CurrentState == "Chase" && fcomp.Instance!.TransitionCount == 1;
        fcomp.AutoTick = true;
        StepComp(fcomp, 0.1f);
        bool autoResumed = fcomp.CurrentState == "Attack" && fcomp.Instance!.TransitionCount == 2 && fevents.Count == 2
                           && fevents[1] == ("Chase", "Attack");
        // ForceState / ResetStateMachine 转发
        fcomp.ForceState("Patrol");
        bool forceForward = fcomp.CurrentState == "Patrol" && fcomp.Instance!.PreviousState == "Attack"
                            && fevents.Count == 3 && fevents[2] == ("Attack", "Patrol")
                            && fcomp.Instance.TransitionCount == 2; // ForceState 不计过渡
        fcomp.ResetStateMachine();
        bool resetForward = fcomp.CurrentState == "Patrol" && fcomp.Instance!.TransitionCount == 0
                            && !fcomp.Blackboard!.GetBool("targetVisible")
                            && Near(fcomp.Blackboard.GetFloat("targetDistance"), 0f) && fevents.Count == 3;
        Check(noAssetOk && loadOk && autoTickOk && noAuto && autoResumed && forceForward && resetForward,
            "COMP AIStateMachineComponent 生命周期：无资产 no-op；LoadAsset 建实例(初始 Patrol/默认参数/不发事件)；AutoTick 驱动 Tick；事件转发；ForceState/Reset 转发",
            $"state={fcomp.CurrentState} events={fevents.Count}");

        // 重新 LoadAsset（同引用）⇒ 强制重建、旧实例退订；StateMachine 赋同引用不重建；赋 null 清空；LoadAsset(null) 清空但写资产名
        var oldInst = fcomp.Instance;
        fcomp.SetParameter("targetVisible", true);
        fcomp.ForceState("Chase");
        int evBeforeReload = fevents.Count;
        fcomp.LoadAsset(guard, "ai/guard.aifsm");
        bool rebuilt = !ReferenceEquals(fcomp.Instance, oldInst) && fcomp.CurrentState == "Patrol"
                       && !fcomp.Blackboard!.GetBool("targetVisible") && fcomp.Instance!.TransitionCount == 0
                       && fevents.Count == evBeforeReload // LoadAsset 重建不触发事件
                       && fcomp.StateMachineAsset == "ai/guard.aifsm";
        var afterReload = fcomp.Instance;
        fcomp.StateMachine = guard; // 同引用：不重建
        bool sameRefNoRebuild = ReferenceEquals(fcomp.Instance, afterReload);
        oldInst!.ForceState("Attack"); // 旧实例已退订：组件不收到事件
        bool unsubscribed = fevents.Count == evBeforeReload;
        fcomp.StateMachine = null;
        bool clearedByNull = fcomp.Instance == null && fcomp.StateMachine == null && fcomp.CurrentState == ""
                             && fcomp.Blackboard == null && fcomp.StateMachineAsset == "ai/guard.aifsm";
        fcomp.LoadAsset(guard, "ai/guard2.aifsm");
        fcomp.LoadAsset(null, "ai/none.aifsm");
        bool nullLoad = fcomp.Instance == null && fcomp.StateMachine == null && fcomp.StateMachineAsset == "ai/none.aifsm"
                        && fcomp.CurrentState == "";
        Check(rebuilt && sameRefNoRebuild && unsubscribed && clearedByNull && nullLoad,
            "COMP AIStateMachineComponent 重建：LoadAsset 同引用强制重建+旧实例退订；StateMachine 赋同引用不重建；赋 null 清空；LoadAsset(null) 清空实例但写资产名",
            $"rebuilt={rebuilt} sameRef={sameRefNoRebuild} unsub={unsubscribed} null={clearedByNull} nullLoad={nullLoad}");

        // 两份组件共享同一资产但实例独立（黑板互不影响）
        var c1 = new AIStateMachineComponent();
        var c2 = new AIStateMachineComponent();
        c1.LoadAsset(guard, "g");
        c2.LoadAsset(guard, "g");
        c1.SetParameter("targetVisible", true);
        StepComp(c1, 0.1f);
        StepComp(c2, 0.1f);
        bool isolated = c1.CurrentState == "Chase" && c2.CurrentState == "Patrol"
                        && !ReferenceEquals(c1.Instance, c2.Instance) && !ReferenceEquals(c1.Blackboard, c2.Blackboard);
        Check(isolated, "COMP AIStateMachineComponent：同一资产多组件各持独立实例/黑板（互不影响）",
            $"c1={c1.CurrentState} c2={c2.CurrentState}");
    }

    // ======================================================================
    //  14. AISystem / AISystemInitializer 接线（用未初始化 EngineGame 壳，不创建窗口）
    // ======================================================================
    private static string _shellDiag = string.Empty;

    /// <summary>构造一个不创建窗口/图形设备的 EngineGame 壳：仅注入 Components 与 Services 两个容器，供接线测试使用。</summary>
    private static EngineGame? CreateGameShell()
    {
        _shellDiag = string.Empty;
        try
        {
            var game = (EngineGame)RuntimeHelpers.GetUninitializedObject(typeof(EngineGame));
            GameServiceContainer? services = null;
            GameComponentCollection? components = null;
            foreach (var field in typeof(Microsoft.Xna.Framework.Game).GetFields(
                         BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                _shellDiag += field.Name + ":" + field.FieldType.Name + " ";
                if (field.FieldType == typeof(GameServiceContainer) && services == null)
                {
                    services = new GameServiceContainer();
                    field.SetValue(game, services);
                }
                else if (field.FieldType == typeof(GameComponentCollection) && components == null)
                {
                    components = new GameComponentCollection();
                    field.SetValue(game, components);
                }
            }
            if (services == null || components == null)
            {
                _shellDiag = "NOT_FOUND " + _shellDiag;
                return null;
            }
            return game;
        }
        catch (Exception ex)
        {
            _shellDiag = ex.GetType().Name + ": " + ex.Message;
            return null;
        }
    }

    private static void SectionAISystemWiring()
    {
        Console.WriteLine("--- ai: system wiring ---");

        // 14.1 类型/接口/契约形状（不依赖 EngineGame 实例）
        bool shapeOk = typeof(IAISystemInitializer).IsInterface
                       && typeof(AISystemInitializer).GetInterfaces().Contains(typeof(IAISystemInitializer))
                       && typeof(AISystemInitializer).IsPublic && !typeof(AISystemInitializer).IsAbstract
                       && typeof(AISystemInitializer).GetConstructor(Type.EmptyTypes) != null
                       && typeof(AISystem).IsPublic && typeof(AISystem).IsSealed
                       && typeof(AISystem).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.PropertyType == typeof(AISystem)
                       && typeof(AISystem).GetProperty("Pathfinding", BindingFlags.Public | BindingFlags.Instance)?.PropertyType == typeof(PathfindingService)
                       && typeof(AISystem).GetProperty("Enabled", BindingFlags.Public | BindingFlags.Instance) != null
                       && typeof(AISystem).GetProperty("UpdateOrder", BindingFlags.Public | BindingFlags.Instance) != null
                       && typeof(AISystem).GetConstructor(new[] { typeof(EngineGame) }) != null
                       && typeof(AISystem).GetMethod("Dispose", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null) != null;
        Check(shapeOk, "WIRE 类型契约：AISystemInitializer : IAISystemInitializer（public 无参构造）；AISystem public sealed（Instance/Pathfinding/Enabled/UpdateOrder/ctor(EngineGame)/Dispose）",
            $"shape={shapeOk}");

        // 14.2 AISystem 构造/Instance/UpdateOrder/Update→Pathfinding.Update/Enabled/Dispose
        var shell = CreateGameShell();
        if (shell == null)
        {
            Check(false, "WIRE EngineGame 壳构造（Components/Services 字段注入）", _shellDiag);
            return;
        }
        Check(true, "WIRE EngineGame 壳构造（未初始化对象 + 注入 Components/Services，不创建窗口）", "ok");

        bool nullThrow = Throws<ArgumentNullException>(() => new AISystem(null!));
        var ai = new ChaseAgentLikeProbe();
        var sys = new AISystem(shell);
        bool ctorOk = nullThrow && ReferenceEquals(AISystem.Instance, sys) && sys.UpdateOrder == 100
                      && sys.Enabled && sys.Pathfinding != null && sys.Pathfinding.PendingCount == 0;
        // Update 推进 Pathfinding 队列
        var grid = MakeGrid(10, 5);
        int cb = 0;
        var h = sys.Pathfinding.Request(grid, grid.CellCenter(0, 2), grid.CellCenter(9, 2), null, _ => cb++);
        bool queued = h.IsPending && sys.Pathfinding.PendingCount == 1;
        sys.Update(Frame(Dt));
        bool processed = queued && cb == 1 && h.IsCompleted && h.Result != null && h.Result.Status == NavPathStatus.Found
                         && sys.Pathfinding.PendingCount == 0;
        // Enabled=false：不推进队列
        int cb2 = 0;
        var h2 = sys.Pathfinding.Request(grid, grid.CellCenter(0, 2), grid.CellCenter(9, 2), null, _ => cb2++);
        sys.Enabled = false;
        sys.Update(Frame(Dt));
        bool paused = cb2 == 0 && h2.IsPending && sys.Pathfinding.PendingCount == 1;
        sys.Enabled = true;
        sys.Update(Frame(Dt));
        bool resumed = cb2 == 1 && h2.IsCompleted && sys.Pathfinding.PendingCount == 0;
        Check(ctorOk && processed && paused && resumed,
            "WIRE AISystem：ctor 置 Instance/UpdateOrder=100/Enabled=true；Update 推进 Pathfinding（请求完成+回调）；Enabled=false 不处理、恢复后继续",
            $"ctor={ctorOk} processed={processed} paused={paused} resumed={resumed}");

        // Instance 语义：后创建覆盖；Dispose 仅清当前实例
        var sys2 = new AISystem(shell);
        bool replaced = ReferenceEquals(AISystem.Instance, sys2);
        sys.Dispose();
        bool disposeOldKeepsNew = ReferenceEquals(AISystem.Instance, sys2);
        sys2.Dispose();
        bool disposeCurrentClears = AISystem.Instance == null;
        Check(replaced && disposeOldKeepsNew && disposeCurrentClears,
            "WIRE AISystem.Instance：后创建覆盖；旧实例 Dispose 不清新实例；当前实例 Dispose 清空",
            $"replaced={replaced} old={disposeOldKeepsNew} clear={disposeCurrentClears}");

        // 14.3 AISystemInitializer：注册 Components + Services，可被 GetService<AISystem> 定位
        var init = new AISystemInitializer();
        bool badArg = Throws<ArgumentException>(() => init.Initialize("not-a-game"))
                      && Throws<ArgumentException>(() => init.Initialize(null!));
        init.Initialize(shell);
        AISystem? viaService = shell.GetService<AISystem>();
        AISystem? viaInstance = AISystem.Instance;
        AISystem? viaComponents = shell.Components.OfType<AISystem>().FirstOrDefault();
        bool wired = badArg && viaService != null && ReferenceEquals(viaService, viaInstance)
                     && ReferenceEquals(viaService, viaComponents) && shell.Components.OfType<AISystem>().Count() == 1;
        Check(wired, "WIRE AISystemInitializer：非 EngineGame/null 抛 ArgumentException；Initialize 后 Components 恰含 1 个 AISystem、Services 可定位、Instance 一致",
            $"badArg={badArg} service={viaService != null} instance={viaInstance != null} comps={shell.Components.OfType<AISystem>().Count()}");

        // 通过服务定位到的系统可正常推进
        int cb3 = 0;
        if (viaService != null)
        {
            viaService.Pathfinding.Request(grid, grid.CellCenter(0, 2), grid.CellCenter(9, 2), null, _ => cb3++);
            viaService.Update(Frame(Dt));
        }
        bool serviceWorks = cb3 == 1 && viaService != null && viaService.Pathfinding.PendingCount == 0;
        viaService?.Dispose();
        Check(serviceWorks && AISystem.Instance == null, "WIRE 经 GetService<AISystem>() 定位的实例可推进寻路队列；Dispose 后 Instance 清空",
            $"cb={cb3} instanceNull={AISystem.Instance == null}");
    }

    /// <summary>占位类型（保持 AISystem 段与其它测试的命名空间使用一致性；不参与断言）。</summary>
    private sealed class ChaseAgentLikeProbe
    {
    }

    // ======================================================================
    //  15. SceneAIBinder 端到端（SceneAssetScene.InitializeCore 自动调用；坏资产宽容降级；空资产解绑）
    // ======================================================================
    private sealed class MemoryBytesLoader : IAssetLoader<byte[]>
    {
        private readonly byte[] _bytes;
        public MemoryBytesLoader(byte[] bytes) => _bytes = bytes;
        public byte[] LoadBytes(ResourceContext ctx) => _bytes;
        public byte[] Construct(byte[] raw, ResourceContext ctx) => raw;
        public void Release(byte[] asset) { }
    }

    private static StoneEngine.Resources.ResourceManager MemoryResources(Dictionary<string, byte[]> assets)
    {
        var rm = new StoneEngine.Resources.ResourceManager();
        rm.Initialize();
        foreach (var kv in assets)
            rm.Register<byte[]>(kv.Key, "mem/" + kv.Key, new MemoryBytesLoader(kv.Value));
        return rm;
    }

    private static SceneNodeData NodeData(string name, params SceneComponentData[] comps)
    {
        var node = new SceneNodeData { Name = name };
        node.Components.AddRange(comps);
        return node;
    }

    private static SceneComponentData CompData(Type type, params (string Key, string Value)[] props)
    {
        var data = new SceneComponentData { Type = type.FullName! };
        foreach (var p in props) data.Properties[p.Key] = JsonSerializer.SerializeToElement(p.Value);
        return data;
    }

    private static Scene BuildAIScene(EngineGame game, SceneDocument doc)
    {
        var registry = new SceneComponentRegistry();
        registry.ScanAssembly(typeof(AISystemInitializer).Assembly);
        var scene = new SceneAssetScene(game, doc, registry, declaresMainCamera: false, isRootScene: false);
        // 直接走 InitializeCore（IInitializableDriver.Initialize）：无窗口壳下不触发 SetState(Active) 的鼠标/窗口访问；
        // 场景装配（SceneBuilder + 全部 Binder 含 SceneAIBinder）与 Player/Editor 完全同源。
        ((IInitializableDriver)scene).Initialize();
        return scene;
    }

    private static void SectionSceneBinding()
    {
        Console.WriteLine("--- ai: scene binder ---");

        var shell = CreateGameShell();
        if (shell == null)
        {
            Check(false, "BIND EngineGame 壳构造", _shellDiag);
            return;
        }

        // 资产：.ainav（含阻挡+额外代价）+ .aifsm（Guard）
        var navGrid = new NavGrid(8, 6, 32f, new Vector2(10f, 20f));
        navGrid.SetBlocked(2, 1, true);
        navGrid.SetExtraCost(3, 3, 2f);
        byte[] navBytes = Encoding.UTF8.GetBytes(NavGridAssetIO.ToJson(navGrid, "Arena"));
        byte[] fsmBytes = Encoding.UTF8.GetBytes(AIStateMachineAssetIO.ToJson(BuildGuardMachine(), "Guard"));
        var assets = new Dictionary<string, byte[]>
        {
            ["ai/arena.ainav"] = navBytes,
            ["ai/guard.aifsm"] = fsmBytes,
        };
        var rm = MemoryResources(assets);
        shell.Services.AddService(typeof(IResourceManager), rm);

        // 15.1 正常绑定：SceneAssetScene.InitializeCore 自动调用 SceneAIBinder（不手动调 Bind）
        var doc = new SceneDocument { Name = "AIScene" };
        doc.Root.Children.Add(NodeData("Enemy", CompData(typeof(ChaseAgentComponent),
            ("NavGridAsset", "ai/arena.ainav"), ("TargetNodeName", "Player"))));
        doc.Root.Children.Add(NodeData("Scout", CompData(typeof(AIPerceptionComponent),
            ("NavGridAsset", "ai/arena.ainav"), ("TargetNodeName", "Player"))));
        doc.Root.Children.Add(NodeData("Guard", CompData(typeof(AIStateMachineComponent),
            ("StateMachineAsset", "ai/guard.aifsm"))));
        doc.Root.Children.Add(NodeData("Player"));
        Scene scene;
        bool initOk = true;
        string initErr = "-";
        try { scene = BuildAIScene(shell, doc); }
        catch (Exception ex) { initOk = false; initErr = ex.GetType().Name + ": " + ex.Message + " @ " + (ex.StackTrace ?? "-").Split('\n')[0].Trim(); scene = null!; }
        var enemyNode = scene == null ? null : FindNode(scene, "Enemy");
        var scoutNode = scene == null ? null : FindNode(scene, "Scout");
        var guardNode = scene == null ? null : FindNode(scene, "Guard");
        var enemyComp = enemyNode?.GetComponent<ChaseAgentComponent>();
        var scoutComp = scoutNode?.GetComponent<AIPerceptionComponent>();
        var guardComp = guardNode?.GetComponent<AIStateMachineComponent>();
        bool bindOk = initOk && enemyComp != null && scoutComp != null && guardComp != null
                      && enemyComp!.Grid != null && scoutComp!.Grid != null
                      && enemyComp.Grid!.Width == 8 && enemyComp.Grid.Height == 6
                      && !enemyComp.Grid.IsWalkable(2, 1) && Near(enemyComp.Grid.GetExtraCost(3, 3), 2f)
                      && Near(enemyComp.Grid.CellSize, 32f) && enemyComp.Grid.Origin == new Vector2(10f, 20f)
                      && scoutComp.Grid!.Width == 8 && scoutComp.Grid.Height == 6
                      && !scoutComp.Grid.IsWalkable(2, 1) && Near(scoutComp.Grid.GetExtraCost(3, 3), 2f)
                      && guardComp!.Instance != null && guardComp.CurrentState == "Patrol"
                      && guardComp.StateMachine != null && guardComp.StateMachine.InitialState == "Patrol"
                      && guardComp.Instance!.Machine == guardComp.StateMachine
                      && guardComp.StateMachineAsset == "ai/guard.aifsm"
                      && enemyComp.TargetNodeName == "Player" && scoutComp.TargetNodeName == "Player";
        Check(bindOk, "BIND SceneAssetScene.InitializeCore 自动调 SceneAIBinder：Chase/Perception.Grid=.ainav（尺寸/阻挡/额外代价/origin/cellSize 一致）；FSM LoadAsset→Instance(Patrol)",
            $"init={initOk}/{initErr} enemyGrid={(enemyComp?.Grid != null)} scoutGrid={(scoutComp?.Grid != null)} guardState={guardComp?.CurrentState ?? "-"}");

        // 幂等重复绑定：可手动再调 Bind；资产重装为新实例、无 warning
        var rebindWarnings = new List<string>();
        bool rebindOk = true;
        string rebindErr = "-";
        try { SceneAIBinder.Bind(shell, scene, rebindWarnings); }
        catch (Exception ex) { rebindOk = false; rebindErr = ex.GetType().Name + ": " + ex.Message; }
        bool rebind = rebindOk && rebindWarnings.Count == 0 && enemyComp != null && enemyComp.Grid != null
                      && !enemyComp.Grid.IsWalkable(2, 1) && guardComp != null && guardComp.Instance != null
                      && guardComp.CurrentState == "Patrol";
        Check(rebind, "BIND 幂等重复绑定：手动再次 Bind 无异常、无 warning、组件仍绑定正确",
            $"warnings={rebindWarnings.Count} err={rebindErr}");

        // 空资产名 ⇒ 清 Grid（Chase/Perception）；FSM 空资产保持实例
        if (scene == null || enemyComp == null || scoutComp == null || guardComp == null)
        {
            Check(false, "BIND 空资产名（前置场景构建失败，跳过）", initErr);
            return;
        }
        var oldGuardInst = guardComp.Instance;
        if (enemyComp != null) { enemyComp.Grid = new NavGrid(2, 2); enemyComp.NavGridAsset = ""; }
        if (scoutComp != null) { scoutComp.Grid = new NavGrid(2, 2); scoutComp.NavGridAsset = ""; }
        guardComp.StateMachineAsset = "";
        var clearWarnings = new List<string>();
        SceneAIBinder.Bind(shell, scene, clearWarnings);
        bool cleared = enemyComp != null && enemyComp.Grid == null && scoutComp != null && scoutComp.Grid == null
                       && guardComp.Instance != null && ReferenceEquals(guardComp.Instance, oldGuardInst)
                       && clearWarnings.Count == 0;
        Check(cleared, "BIND 空资产名：Chase/Perception.Grid 清空；FSM 空资产保持原实例；无 warning", $"warnings={clearWarnings.Count}");

        // 15.2 坏资产/缺失资产：不抛、warning、组件降级为空；好资产仍绑定
        var failAssets = new Dictionary<string, byte[]>(assets)
        {
            ["ai/broken.ainav"] = Encoding.UTF8.GetBytes("{not json"),
            ["ai/broken.aifsm"] = Encoding.UTF8.GetBytes("{not json"),
        };
        var rm2 = MemoryResources(failAssets);
        var failShell = CreateGameShell();
        if (failShell == null) { Check(false, "BIND 失败场景壳构造", _shellDiag); return; }
        failShell.Services.AddService(typeof(IResourceManager), rm2);
        var failDoc = new SceneDocument { Name = "AIFailScene" };
        failDoc.Root.Children.Add(NodeData("MissingNav", CompData(typeof(ChaseAgentComponent), ("NavGridAsset", "ai/missing.ainav"))));
        failDoc.Root.Children.Add(NodeData("BrokenNav", CompData(typeof(AIPerceptionComponent), ("NavGridAsset", "ai/broken.ainav"))));
        failDoc.Root.Children.Add(NodeData("MissingFsm", CompData(typeof(AIStateMachineComponent), ("StateMachineAsset", "ai/missing.aifsm"))));
        failDoc.Root.Children.Add(NodeData("BrokenFsm", CompData(typeof(AIStateMachineComponent), ("StateMachineAsset", "ai/broken.aifsm"))));
        failDoc.Root.Children.Add(NodeData("GoodFsm", CompData(typeof(AIStateMachineComponent), ("StateMachineAsset", "ai/guard.aifsm"))));
        Scene failScene = null!;
        bool failNoThrow = true;
        string failErr = "-";
        try { failScene = BuildAIScene(failShell, failDoc); }
        catch (Exception ex) { failNoThrow = false; failErr = ex.GetType().Name + ": " + ex.Message; }
        var missingNav = failScene == null ? null : FindNode(failScene, "MissingNav")?.GetComponent<ChaseAgentComponent>();
        var brokenNav = failScene == null ? null : FindNode(failScene, "BrokenNav")?.GetComponent<AIPerceptionComponent>();
        var missingFsm = failScene == null ? null : FindNode(failScene, "MissingFsm")?.GetComponent<AIStateMachineComponent>();
        var brokenFsm = failScene == null ? null : FindNode(failScene, "BrokenFsm")?.GetComponent<AIStateMachineComponent>();
        var goodFsm = failScene == null ? null : FindNode(failScene, "GoodFsm")?.GetComponent<AIStateMachineComponent>();
        bool degrade = failNoThrow && missingNav != null && brokenNav != null && missingFsm != null && brokenFsm != null && goodFsm != null
                       && missingNav!.Grid == null && brokenNav!.Grid == null
                       && missingFsm!.Instance == null && brokenFsm!.Instance == null
                       && goodFsm!.Instance != null && goodFsm.CurrentState == "Patrol";
        Check(degrade, "BIND 坏/缺失资产宽容降级：缺失 .ainav/.aifsm 与损坏 JSON 均不抛、组件 Grid/Instance 为空；同场景好资产仍正常绑定",
            $"noThrow={failNoThrow}/{failErr} good={goodFsm?.CurrentState ?? "-"}");

        // 手工 Bind 收集 warning：包含每个失败资产名，不抛
        var failWarnings = new List<string>();
        bool failBindOk = true;
        string failBindErr = "-";
        try { SceneAIBinder.Bind(failShell, failScene, failWarnings); }
        catch (Exception ex) { failBindOk = false; failBindErr = ex.GetType().Name + ": " + ex.Message; }
        bool warnOk = failBindOk && failWarnings.Any(w => w.Contains("ai/missing.ainav"))
                      && failWarnings.Any(w => w.Contains("ai/broken.ainav"))
                      && failWarnings.Any(w => w.Contains("ai/missing.aifsm"))
                      && failWarnings.Any(w => w.Contains("ai/broken.aifsm"))
                      && goodFsm != null && goodFsm.Instance != null && goodFsm.CurrentState == "Patrol";
        Check(warnOk, "BIND 失败 warning：缺失/损坏资产各自写入 warning（含资产名）；不抛；好资产保持绑定",
            $"warn={failWarnings.Count} err={failBindErr}");

        // 15.3 宽容降级：null game/scene、无 IResourceManager 均不抛
        bool nullTolerant = true;
        string nullErr = "-";
        try
        {
            SceneAIBinder.Bind(null!, null!);
            SceneAIBinder.Bind(shell, null!, null);
            SceneAIBinder.Bind(null!, scene, null);
            var shellNoRm = CreateGameShell();
            if (shellNoRm == null) { nullTolerant = false; nullErr = "shell2 failed: " + _shellDiag; }
            else
            {
                var emptyScene = BuildAIScene(shellNoRm, new SceneDocument { Name = "NoRm" });
                SceneAIBinder.Bind(shellNoRm, emptyScene, null);
            }
        }
        catch (Exception ex) { nullTolerant = false; nullErr = ex.GetType().Name + ": " + ex.Message; }
        Check(nullTolerant, "BIND 宽容降级：game/scene 为 null、无 IResourceManager 均不抛（场景装配不因 AI 绑定中断）", nullErr);

        // 15.4 场景内目标解析（TargetNodeName 取最近 / TargetTag 回退 / 名称优先 / 自身排除 / 无目标 Idle）
        var rm3 = MemoryResources(new Dictionary<string, byte[]>());
        var targetShell = CreateGameShell();
        if (targetShell == null) { Check(false, "BIND 目标解析场景壳构造", _shellDiag); return; }
        targetShell.Services.AddService(typeof(IResourceManager), rm3);
        var tdoc = new SceneDocument { Name = "TargetScene" };
        tdoc.Root.Children.Add(NodeData("Hunter", CompData(typeof(ChaseAgentComponent), ("TargetNodeName", "Player"))));
        tdoc.Root.Children.Add(NodeData("Watcher", CompData(typeof(AIPerceptionComponent), ("TargetNodeName", "Player"))));
        tdoc.Root.Children.Add(NodeData("TagHunter", CompData(typeof(ChaseAgentComponent),
            ("TargetNodeName", "MissingName"), ("TargetTag", "hero"))));
        tdoc.Root.Children.Add(NodeData("NameFirst", CompData(typeof(ChaseAgentComponent),
            ("TargetNodeName", "NoSuch"), ("TargetTag", "hero"))));
        tdoc.Root.Children.Add(NodeData("Lonely", CompData(typeof(ChaseAgentComponent), ("TargetNodeName", "Nobody"))));
        tdoc.Root.Children.Add(NodeData("Target", CompData(typeof(ChaseAgentComponent), ("TargetNodeName", "Target"))));
        tdoc.Root.Children.Add(NodeData("Player"));
        tdoc.Root.Children.Add(NodeData("Player"));
        tdoc.Root.Children.Add(NodeData("NoSuch"));
        Scene tscene = BuildAIScene(targetShell, tdoc);
        var all = Scene.EnumerateAllNodesRecursive(tscene).ToList();
        Node? NodeOf(string name) => all.FirstOrDefault(n => n.Name == name);
        var players = all.Where(n => n.Name == "Player").ToList();
        var nearPlayer = players[0];
        var farPlayer = players[1];
        var noSuch = NodeOf("NoSuch")!;
        var hunterNode = NodeOf("Hunter")!;
        var watcherNode = NodeOf("Watcher")!;
        var tagHunterNode = NodeOf("TagHunter")!;
        var nameFirstNode = NodeOf("NameFirst")!;
        var lonelyNode = NodeOf("Lonely")!;
        var selfNamedNode = NodeOf("Target")!;
        hunterNode.Transform.SetPosition2D(new Vector2(0f, 0f));
        watcherNode.Transform.SetPosition2D(new Vector2(0f, 0f));
        tagHunterNode.Transform.SetPosition2D(new Vector2(0f, 0f));
        nameFirstNode.Transform.SetPosition2D(new Vector2(0f, 0f));
        lonelyNode.Transform.SetPosition2D(new Vector2(0f, 0f));
        selfNamedNode.Transform.SetPosition2D(new Vector2(0f, 0f));
        nearPlayer.Transform.SetPosition2D(new Vector2(160f, 0f));
        farPlayer.Transform.SetPosition2D(new Vector2(500f, 0f));
        noSuch.Transform.SetPosition2D(new Vector2(300f, 0f));
        nearPlayer.Tag = "hero";
        noSuch.Tag = "hero";
        var hunter = hunterNode.GetComponent<ChaseAgentComponent>()!;
        var watcher = watcherNode.GetComponent<AIPerceptionComponent>()!;
        var tagHunter = tagHunterNode.GetComponent<ChaseAgentComponent>()!;
        var nameFirst = nameFirstNode.GetComponent<ChaseAgentComponent>()!;
        var lonely = lonelyNode.GetComponent<ChaseAgentComponent>()!;
        var selfNamed = selfNamedNode.GetComponent<ChaseAgentComponent>()!;
        bool sceneEnabled = hunter.Enabled && watcher.Enabled;
        StepComp(hunter, Dt);
        bool hunterOk = hunter.ResolvedTarget == nearPlayer && hunter.Mode == ChaseMode.Direct
                        && hunterNode.Transform.GetWorldPosition2D().X > 0f;
        StepComp(watcher, Dt);
        bool watcherOk = watcher.ResolvedTarget == nearPlayer && watcher.CanSeeTarget && watcher.HasTarget
                         && watcher.DetectedTarget == nearPlayer
                         && watcher.LastKnownTargetPosition == new Vector2(160f, 0f);
        StepComp(tagHunter, Dt);
        bool tagOk = tagHunter.ResolvedTarget == nearPlayer && tagHunter.Mode == ChaseMode.Direct;
        StepComp(nameFirst, Dt);
        bool nameFirstOk = nameFirst.ResolvedTarget == noSuch && nameFirst.Mode == ChaseMode.Direct;
        StepComp(lonely, Dt);
        bool lonelyOk = lonely.ResolvedTarget == null && lonely.Mode == ChaseMode.Idle
                        && lonelyNode.Transform.GetWorldPosition2D() == Vector2.Zero;
        StepComp(selfNamed, Dt);
        bool selfOk = selfNamed.ResolvedTarget == null && selfNamed.Mode == ChaseMode.Idle;
        Check(sceneEnabled && hunterOk && watcherOk && tagOk && nameFirstOk && lonelyOk && selfOk,
            "BIND 场景内目标解析：TargetNodeName 取最近（160 而非 500）；TargetTag 回退（名称未命中取最近带 tag 节点）；名称命中优先于 tag；自身排除；无目标 Idle；场景内组件 Enabled 自动初始化",
            $"enabled={sceneEnabled} hunter={hunter.ResolvedTarget?.Name ?? "null"} watcher={watcher.DetectedTarget?.Name ?? "null"} tag={tagHunter.ResolvedTarget?.Name ?? "null"} nameFirst={nameFirst.ResolvedTarget?.Name ?? "null"} lonely={lonely.Mode} self={selfNamed.Mode}");
    }

    private static Node? FindNode(Scene scene, string name)
        => Scene.EnumerateAllNodesRecursive(scene).FirstOrDefault(n => n.Name == name);
}
