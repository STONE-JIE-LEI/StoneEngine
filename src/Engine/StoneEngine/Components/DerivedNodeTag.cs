using System;

namespace StoneEngine.Components
{
    /// <summary>
    /// 运行期派生产物标记：凡由引擎功能组件在运行时生成、**不应进入存档**的节点都携带此组件。
    /// <para>
    /// 典型生产者（Tilemap 模块）：<c>TilemapCollision2D</c> 生成的碰撞体节点、
    /// <c>TilemapEventZone</c> 生成的事件区节点、<c>TilemapObjectSpawner</c> 生成的对象节点。
    /// 这些节点在加载时会由各功能组件依据"地图数据 + 版本"**重新构建**，
    /// 若写入存档会造成重复实体与孤儿节点。
    /// </para>
    /// <para>
    /// 判定由 <c>StoneEngine.Save.SaveSystem.DerivedNodeFilter</c> 消费：
    /// 采集阶段命中即整棵子树跳过（含其子孙）。
    /// </para>
    /// <para>
    /// 用法（生产者侧，创建节点后立即挂载）：
    /// <code>node.Components.Add(new DerivedNodeTag("TilemapCollision2D"));</code>
    /// </para>
    /// </summary>
    public sealed class DerivedNodeTag : Component
    {
        /// <summary>标记来源（用于诊断；如 "TilemapCollision2D"）。可为 null。</summary>
        public string Source { get; }

        /// <summary>构造派生产物标记。</summary>
        /// <param name="source">生产者名称（诊断用）。</param>
        public DerivedNodeTag(string? source = null) => Source = source ?? string.Empty;

        /// <summary>
        /// 判定节点是否携带派生标记（即"不应入档"）。命中即整棵子树跳过。
        /// <para>
        /// 之所以作为静态方法放在标签本体：判定规则属横切关注点，存档系统
        /// （<c>SaveSystem.DerivedNodeFilter</c>）与其验证工具都需复用，放在这里可避免
        /// 为了共享一个谓词而公开存档模块的内部类型。
        /// </para>
        /// </summary>
        /// <param name="node">待判定节点；null 返回 false。</param>
        /// <returns>true 表示派生节点。</returns>
        public static bool IsDerived(Nodes.Node? node)
        {
            if (node == null) return false;
            foreach (IComponent c in node.Components)
            {
                if (c is DerivedNodeTag) return true;
            }
            return false;
        }

        /// <inheritdoc />
        public override string ToString() => $"DerivedNodeTag({Source})";
    }
}
