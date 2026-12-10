using System;
using System.Collections.Generic;

namespace StoneEngine.Tilemap.Functional;

/// <summary>
/// <b>实心瓦片占位网格 → 连通区域边界环</b>（<see cref="CollisionBodyMode.Union"/> 的核心算法；
/// 纯函数、零引擎依赖 ⇒ 可在 <c>tools/StoneEngine.ConsoleVerify</c> 逐条断言）。
/// <para>
/// 输入 = 一个格矩形范围 + 实心判定；输出 = 若干由<b>格点</b>（格的角）构成的闭合环 ——
/// 每个<b>正环</b>（有向面积 &gt; 0）即一片"隔空不相邻"实心区域的精确边界（<b>可为凹形</b>）：
/// n 个互不相邻的区域 ⇒ n 个正环。
/// </para>
/// <para>
/// <b>语义裁决（不变量，而非环数公式）</b>：环集的正确性由<b>逐格净绕数</b>钉死 —— 对每个格中心求全部环的
/// 绕数之和，<b>实心格恒 = 1、空格恒 = 0</b>。据此：
/// <list type="bullet">
/// <item><b>正环数 == 实心 4 邻连通分量数</b>（用户语义："n 个有效网格区域 ⇒ n 个合成大多边形"）。</item>
/// <item><b>有向面积和 == 实心格数</b>；每条边的"材料侧恒实心、空侧恒空"。</item>
/// <item>被完全包围的空腔<b>通常</b>各自成<b>负环</b>（洞环，可被调用方各自成体以保持空腔）；
/// 但当空腔与相邻区域<b>仅角点相接</b>、且该角点对角两侧的实心格属于<b>不同</b>分量时，
/// 空腔边界会由相邻分量的环共同覆盖（不再独立成环）—— 物理上该点被两条环同时封闭，
/// 净绕数不变量保证分类仍精确。<b>因此不要假设"环数 == 分量数 + 洞数"</b>。</item>
/// </list>
/// </para>
/// <para>
/// <b>算法</b>
/// <list type="number">
/// <item>每个实心格贡献 4 条有向格边（左上→右上→右下→左下）；与实心邻格共享的边（内边）相互抵消
/// ⇒ 余下的边集必为若干闭环。</item>
/// <item>按"入射方向 → <b>最右转</b>出边"追踪闭环。格点歧义（例如两个仅角点相接的格 ⇒ 该点 2 入 2 出）
/// 由该规则<b>确定性配对</b>（恒与"本格自己的角"配对，不与对角格的边交叉）——
/// 因此本算法<b>不需要</b>"4 邻 / 8 邻"参数。</item>
/// <item>格点上"两瓣仅角点相接"会让一条闭合走线<b>两次经过同一格点</b>（同一区域的两瓣，或区域与洞相切）⇒
/// 在重复顶点处拆成两条走线，最终得到<b>全简单环</b>（顶点互不重复）。若该格点两侧的实心格属于
/// <b>不同</b>分量，则本就不在同一走线里（两条环仅共点、无需拆分）。</item>
/// <item>可选丢弃 180° 共线中间点（<paramref name="mergeCollinear"/>，默认开；关闭时保留原始阶梯顶点，
/// 便于调试与取证）。</item>
/// </list>
/// </para>
/// <para>
/// <b>约定</b>
/// <list type="bullet">
/// <item><b>范围语义</b>：<paramref name="solid"/> <b>只在</b> <c>[x0,x1)×[y0,y1)</c> 内被调用，范围外一律视为空
/// ⇒ 环在范围边界处闭合（分块图层按块调用即为"块边界截断"，与 <see cref="CollisionBodyMode.Merged"/>
/// 的按行合并同哲学）。邻块各自的环沿同一条块边界相接 —— 静态-静态不产生反应，物理与视觉都无缝。</item>
/// <item><b>绕向（几何自洽约定）</b>：沿环行进时材料恒在 <c>cross(行进方向, 指向材料) &gt; 0</c> 的一侧；
/// 外环有向面积 &gt; 0、洞环 &lt; 0。外环与洞环按<b>同一规则</b>生成，物理侧无需分类。
/// <para>
/// ★ 该绕向<b>不是</b>阻挡成立的前提：Aether 的 ChainShape 是<b>两侧碰撞、任意绕向均可</b>
/// （类文档原文："The chain has two-sided collision ... Therefore, you may use any winding order."，
/// 并经 ConsoleVerify <c>TILEUNION</c> 段四面实测：内/外侧、正/反绕向行为一致）。
/// 保留统一绕向是为了几何自洽（便于以"材料侧恒实心"作纯函数断言）与将来换单侧表示时无需返工。
/// </para></item>
/// <item><b>洞</b>：被实心完全包围的空腔通常作为<b>独立的负环</b>输出（引擎"1 刚体 1 夹具"约束下由调用方各自成体），
/// 语义 = 洞内保持空腔；角点相接的例外情形见上方"语义裁决"。</item>
/// </list>
/// </para>
/// <para>复杂度 O(格数)；最坏形态（棋盘状孤立格）退化为"每格一环"，与 <see cref="CollisionBodyMode.Simple"/> 同量级。</para>
/// </summary>
public static class TileRegionOutline
{
    /// <summary>
    /// 提取范围内全部实心占位的边界闭环。
    /// </summary>
    /// <param name="x0">范围起点列（含）。</param>
    /// <param name="y0">范围起点行（含）。</param>
    /// <param name="x1">范围终点列（不含）。</param>
    /// <param name="y1">范围终点行（不含）。</param>
    /// <param name="solid">实心判定（<b>仅范围内</b>被调用；范围外由本方法直接视为空）。</param>
    /// <param name="mergeCollinear">是否丢弃 180° 共线中间点（默认是）。</param>
    /// <returns>格点环列表（顶点 = 格索引空间中的格角，按行进顺序排列；首点不重复出现在末尾）。</returns>
    public static List<List<(int X, int Y)>> Build(int x0, int y0, int x1, int y1,
        Func<int, int, bool> solid, bool mergeCollinear = true)
    {
        var loops = new List<List<(int X, int Y)>>();
        if (solid == null || x1 <= x0 || y1 <= y0) return loops;

        // ★ 范围外一律视为空（且不调用 solid）：这是"块边界截断"语义的唯一落点。
        bool SolidAt(int x, int y)
            => x >= x0 && x < x1 && y >= y0 && y < y1 && solid(x, y);

        // ① 有向格边（内边抵消：只在与实心邻格共享的那一侧不产生边）
        var edges = new List<((int X, int Y) From, (int X, int Y) To)>();
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                if (!solid(x, y)) continue;
                if (!SolidAt(x, y - 1)) edges.Add(((x, y), (x + 1, y)));
                if (!SolidAt(x + 1, y)) edges.Add(((x + 1, y), (x + 1, y + 1)));
                if (!SolidAt(x, y + 1)) edges.Add(((x + 1, y + 1), (x, y + 1)));
                if (!SolidAt(x - 1, y)) edges.Add(((x, y + 1), (x, y)));
            }
        }
        if (edges.Count == 0) return loops;

        // 出边索引（按起点分组；格点上最多 4 条出边 —— 棋盘状 4 格共角）
        var outEdges = new Dictionary<(int X, int Y), List<int>>(edges.Count);
        for (int i = 0; i < edges.Count; i++)
        {
            if (!outEdges.TryGetValue(edges[i].From, out var list))
                outEdges[edges[i].From] = list = new List<int>(2);
            list.Add(i);
        }

        // ② 追踪闭环：沿"最右转"走；每条边恰属于一个环。
        //   ★ 正确性依据（可穷举证明）：本边集在任意格点上 |入| = |出| ∈ {0,1,2}；
        //     =2 的充要条件是"两个对角相邻的格同时实心"（其余 14 种邻接组合均为 0 或 1）。
        //     两种 2-入 2-出 情形下，最右转规则给出的配对均为双射（= 恒与"本格自己的角"配对，
        //     绝不与对角格的边交叉）⇒ 追踪必闭合、且每条边恰被消费一次。
        var used = new bool[edges.Count];
        var walks = new List<List<(int X, int Y)>>();
        for (int start = 0; start < edges.Count; start++)
        {
            if (used[start]) continue;
            var walk = new List<(int X, int Y)>();
            int cur = start;
            while (true)
            {
                used[cur] = true;
                walk.Add(edges[cur].From);
                int next = PickNextEdge(edges, outEdges, used, cur);
                if (next < 0) break;   // 回到起点时该处已无未用出边 ⇒ 环闭合
                cur = next;
            }
            if (walk.Count >= 3) walks.Add(walk);
        }

        // ③ 去自接触：格点上"两瓣仅角点相接"的歧义会让同一条闭合走线两次经过同一格点
        //   （例如某区域与某个洞的边界在该点相切）。在重复顶点处把走线拆成两条 ——
        //   经典做法，结果 = 若干<b>简单环</b>（顶点互不重复），且逐边方向不变（绕向约定不受影响）。
        foreach (var walk in walks)
        {
            var simple = new List<List<(int X, int Y)>>();
            SplitSelfTouching(walk, simple);
            foreach (var loop in simple)
                loops.Add(mergeCollinear ? SimplifyCollinear(loop) : loop);
        }
        return loops;
    }

    /// <summary>
    /// 把一条可能自接触的闭合走线拆成若干<b>简单环</b>（顶点互不重复）。
    /// <para>做法：扫描到重复顶点 <c>v[i] == v[j] (j &lt; i)</c> 时，<c>[j, i)</c> 段本身闭合 ⇒ 独立成环，
    /// 余下首尾相接仍闭合 ⇒ 递归处理。确定性（总取最先出现的重复对）。</para>
    /// <para>子环顶点数 ≥4 恒成立：环需要成对的进出边，而"同一线段的反向两条边"在此边集中不可能同时存在
    /// （共享边即内边、已被抵消）⇒ 不会产生 2 顶点的退化环。</para>
    /// </summary>
    private static void SplitSelfTouching(List<(int X, int Y)> walk, List<List<(int X, int Y)>> output)
    {
        var firstIndex = new Dictionary<(int X, int Y), int>(walk.Count);
        for (int i = 0; i < walk.Count; i++)
        {
            if (firstIndex.TryGetValue(walk[i], out int j))
            {
                var inner = walk.GetRange(j, i - j);
                var rest = new List<(int X, int Y)>(walk.Count - inner.Count);
                rest.AddRange(walk.GetRange(i, walk.Count - i));
                rest.AddRange(walk.GetRange(0, j));
                SplitSelfTouching(inner, output);
                SplitSelfTouching(rest, output);
                return;
            }
            firstIndex[walk[i]] = i;
        }
        if (walk.Count >= 3) output.Add(walk);
    }

    /// <summary>
    /// 在环的当前顶点处挑出"相对入射方向最右转"的未用出边。
    /// <para>判据 = 最大化 <c>cross(入射方向, 候选方向)</c>（值空间坐标下的定值比较，与朝向无关）。</para>
    /// </summary>
    private static int PickNextEdge(List<((int X, int Y) From, (int X, int Y) To)> edges,
        Dictionary<(int X, int Y), List<int>> outEdges, bool[] used, int cur)
    {
        var v = edges[cur].To;
        if (!outEdges.TryGetValue(v, out var list)) return -1;

        int hx = edges[cur].To.X - edges[cur].From.X;
        int hy = edges[cur].To.Y - edges[cur].From.Y;

        int best = -1, bestCross = int.MinValue;
        for (int i = 0; i < list.Count; i++)
        {
            int idx = list[i];
            if (used[idx]) continue;
            int cx = edges[idx].To.X - edges[idx].From.X;
            int cy = edges[idx].To.Y - edges[idx].From.Y;
            int cross = hx * cy - hy * cx;
            if (cross > bestCross)
            {
                bestCross = cross;
                best = idx;
            }
        }
        return best;
    }

    /// <summary>
    /// 丢弃 180° 共线中间点（回折点必须保留）。
    /// <para>★ 判定用<b>原始环</b>的相邻点（不是已删点的结果集）：一次遍历即可 ——
    /// 共线串的中间点全被丢弃后，其两端点构成的新边与原方向一致，不会产生新的共线三元组；角点恒被保留。</para>
    /// </summary>
    private static List<(int X, int Y)> SimplifyCollinear(List<(int X, int Y)> loop)
    {
        int n = loop.Count;
        if (n <= 4) return loop;
        var result = new List<(int X, int Y)>(n);
        for (int i = 0; i < n; i++)
        {
            var prev = loop[(i - 1 + n) % n];
            var cur = loop[i];
            var next = loop[(i + 1) % n];
            int ax = cur.X - prev.X, ay = cur.Y - prev.Y;
            int bx = next.X - cur.X, by = next.Y - cur.Y;
            bool collinear = ax * by - ay * bx == 0;
            bool sameDir = ax * bx + ay * by > 0;   // 同向（回折点保留）
            if (collinear && sameDir) continue;
            result.Add(cur);
        }
        return result;
    }
}
