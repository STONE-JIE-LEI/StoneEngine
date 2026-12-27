using System;
using System.Collections.Generic;

namespace StoneEngine.Editor
{
    /// <summary>
    /// <b>节点叠放次序的统一规则</b>（渲染收集 tie-break / 层级面板排序 / 拖放规整共用这一份）。
    /// <para>
    /// ★ 2026-12-27 起：<b>视口选择（含选择穿透列表）不再使用本类的层级路径</b>，改为按
    /// 「图层绘制顺序 → 对象 Order」排序（见 <c>ScenePicker.PickAll</c>），与左侧层级面板顺序无关；
    /// 本类仍服务于渲染/层级面板自身的次序语义。
    /// </para>
    /// <para>
    /// 约定（与用户约定一致）：
    /// <list type="bullet">
    /// <item><b>数值越大越靠前</b>（覆盖在上面）——与 <c>RenderableComponent.Order</c>（层内排序值，越大越后画）同向；</item>
    /// <item>新添加的节点排在同层<b>最后 = 最前</b>，其次序值 = 同层现有最大值 + 1（<see cref="NextSiblingOrder"/>）；</item>
    /// <item>层级面板里的位置 = 次序值的<b>唯一事实来源</b>：重排后把同层规整成 <c>0..n-1</c>（<see cref="NormalizedOrder"/>）；</item>
    /// <item><b>子节点永远在其父节点的"槽位"内</b>：比较两个节点谁在前，按<b>从根到该节点的逐级次序</b>做字典序比较
    ///   （<see cref="ComparePaths"/>）——所以子节点永远不会盖过"父节点的同级或更高级"的节点，
    ///   就像 Godot 的节点树：子树整块待在父节点那一层的位置里。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class NodeOrdering
    {
        /// <summary>渲染组件的层内排序值属性名（<c>RenderableComponent&lt;T&gt;.Order</c>；检查器标签「排序」）。</summary>
        public const string OrderPropertyName = "Order";

        /// <summary>
        /// 层级路径的字典序比较：<b>逐级</b>比次序，第一个不同者定胜负。
        /// </summary>
        /// <param name="a">节点 A 的路径（根 → A，每级是"该级内的次序"）。</param>
        /// <param name="b">节点 B 的路径。</param>
        /// <returns>&gt;0 表示 A 更靠前（覆盖 B）；&lt;0 更靠后；0 完全同级同序。</returns>
        public static int ComparePaths(IReadOnlyList<int> a, IReadOnlyList<int> b)
        {
            if (a == null) return b == null ? 0 : -1;
            if (b == null) return 1;
            int n = Math.Min(a.Count, b.Count);
            for (int i = 0; i < n; i++)
            {
                int c = a[i].CompareTo(b[i]);
                if (c != 0) return c;
            }
            // 前缀相同：更深的那个在"父槽位内"，靠前（子节点画在父之上，但仍在其后兄弟之下）
            return a.Count.CompareTo(b.Count);
        }

        /// <summary>把"本级的次序"追加到父路径后面，得到该节点的层级路径。</summary>
        /// <param name="parentPath">父节点的路径（可为空 = 顶层）。</param>
        /// <param name="levelOrder">本节点在其兄弟中的次序（越大越靠前）。</param>
        public static int[] AppendLevel(IReadOnlyList<int>? parentPath, int levelOrder)
        {
            int n = parentPath?.Count ?? 0;
            var path = new int[n + 1];
            for (int i = 0; i < n; i++) path[i] = parentPath![i];
            path[n] = levelOrder;
            return path;
        }

        /// <summary>
        /// 新节点应得的次序值 = 同层现有最大次序 + 1（同层没有节点时为 0）。
        /// ★ 约定：<b>越晚添加越靠前</b>（覆盖先添加的）。
        /// </summary>
        /// <param name="existingSiblingOrders">同层现有节点的次序值。</param>
        public static int NextSiblingOrder(IEnumerable<int>? existingSiblingOrders)
        {
            int max = int.MinValue;
            if (existingSiblingOrders != null)
                foreach (var o in existingSiblingOrders) if (o > max) max = o;
            return max == int.MinValue ? 0 : max + 1;
        }

        /// <summary>层级面板里第 <paramref name="index"/> 个（0 = 列表最上 = 最靠后）节点的规整次序值。</summary>
        /// <param name="index">列表下标。</param>
        public static int NormalizedOrder(int index) => index < 0 ? 0 : index;

        /// <summary>拖拽落点分区类型。</summary>
        public enum NodeDropZone
        {
            /// <summary>插到目标节点<b>之前</b>（面板更靠上 ⇒ 更靠后一层）。</summary>
            InsertBefore,
            /// <summary>成为目标节点的<b>子节点</b>（追加到其子列表末尾 = 子层最靠前）。</summary>
            MakeChild,
            /// <summary>插到目标节点<b>之后</b>（面板更靠下 ⇒ 更靠前）。</summary>
            InsertAfter,
        }

        /// <summary>上/下带占比：行高的 28% 作为"插入前/插入后"的判定带，中间 44% 为"成为子节点"。</summary>
        public const float DropEdgeBandRatio = 0.28f;

        /// <summary>
        /// 按"鼠标在目标行内的相对纵向位置"判定落点分区（0 = 行顶，1 = 行底）。
        /// <para>交互约定（与主流编辑器一致）：贴上行上沿 = 插到它前面；贴下沿 = 插到它后面；
        /// 落在行中间 = 成为它的子节点。</para>
        /// </summary>
        /// <param name="relativeY">行内相对纵向位置（0..1，越界自动夹取）。</param>
        public static NodeDropZone DropZoneOf(float relativeY)
        {
            if (relativeY < DropEdgeBandRatio) return NodeDropZone.InsertBefore;
            if (relativeY > 1f - DropEdgeBandRatio) return NodeDropZone.InsertAfter;
            return NodeDropZone.MakeChild;
        }

        /// <summary>
        /// 计算插入下标（<b>先摘除后插入</b>语义）：目标在下标 <paramref name="targetIndexAfterRemoval"/>，
        /// 「插入前」= 该下标，「插入后」= 该下标 + 1。
        /// </summary>
        /// <param name="targetIndexAfterRemoval">摘除被拖节点<b>之后</b>，目标节点在其列表里的下标。</param>
        /// <param name="zone">落点分区（<see cref="NodeDropZone.MakeChild"/> 视为追加到末尾）。</param>
        /// <param name="listCountAfterRemoval">摘除后该列表的元素数。</param>
        public static int InsertIndexFor(int targetIndexAfterRemoval, NodeDropZone zone, int listCountAfterRemoval)
        {
            int idx = zone switch
            {
                NodeDropZone.InsertBefore => targetIndexAfterRemoval,
                NodeDropZone.InsertAfter => targetIndexAfterRemoval + 1,
                _ => listCountAfterRemoval,
            };
            return Math.Clamp(idx, 0, Math.Max(0, listCountAfterRemoval));
        }
    }
}
