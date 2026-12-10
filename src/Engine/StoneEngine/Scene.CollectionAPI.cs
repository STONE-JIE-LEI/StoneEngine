using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Nodes;

namespace StoneEngine
{
    /// <summary>
    /// <b>Scene 的集合访问分类</b>（partial）：节点树的读取与语义化结构变更。
    /// <para>
    /// 2026-12-01 起不再提供 <c>NodeAPI</c> 静态类：场景级操作归位到场景自身
    /// （<c>scene.FindNode(...)</c> / <c>scene.GetNodes()</c>），静态入口留在
    /// <see cref="Node"/> 的类型上（<c>Node.Find(scene, …)</c>）作为语法糖。
    /// </para>
    /// <para><c>Scene.Nodes</c> 保持 <c>internal</c>；本类返回的集合一律是快照。</para>
    /// </summary>
    public abstract partial class Scene
    {
        /// <summary>场景内全部节点（<b>快照</b>，节点树扁平遍历序）。</summary>
        public IReadOnlyList<Node> GetNodes() => Nodes.GetNodes().ToArray();

        /// <summary>场景内节点总数。</summary>
        public int NodeCount => Nodes.GetNodes().Count;

        /// <summary>按路径查找节点（<c>"Player/Weapon"</c>）；未找到返回 null。</summary>
        public Node? FindNode(string? path)
            => string.IsNullOrEmpty(path) ? null : Nodes.FindNode(path);

        /// <summary>按名称查找（深度优先第一个命中）。</summary>
        public Node? FindNodeByName(string? name)
            => string.IsNullOrEmpty(name) ? null : Nodes.FindNodeByName(name);

        /// <summary>按数字 Id 查找。</summary>
        public Node? FindNodeById(long id) => Nodes.FindNodeById(id);

        /// <summary>按 Guid 查找。</summary>
        public Node? FindNodeByGuid(Guid guid) => Nodes.FindNodeByGuid(guid);

        /// <summary>节点是否属于本场景（引用相等）。</summary>
        public bool ContainsNode(Node? node)
            => node != null && Nodes.GetNodes().Any(n => ReferenceEquals(n, node));

        /// <summary>清空场景全部节点（保留根结构）。</summary>
        public void ClearNodes() => Nodes.Clear();

        /// <summary>替换场景根节点。</summary>
        public void SetRoot(Node root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            Nodes.SetRoot(root);
        }

        /// <summary>遍历场景内全部节点（快照后回调，回调里增删安全）。</summary>
        public void ForEachNode(Action<Node> visitor)
        {
            if (visitor == null) return;
            foreach (Node node in Nodes.GetNodes().ToArray())
                visitor(node);
        }
    }
}
