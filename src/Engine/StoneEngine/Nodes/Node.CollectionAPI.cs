using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Components;

namespace StoneEngine.Nodes
{
    /// <summary>
    /// <b>Node 的集合访问分类</b>（partial）：节点树 / 组件表的读取与语义化结构变更。
    /// <para>
    /// 2026-12-01 起不再提供 <c>NodeAPI</c> 静态类 —— 集合 API 归位到<b>类型自身</b>
    /// （<c>Node.Find</c> / <c>node.GetChildren()</c>），用 partial 文件分分类组织。
    /// </para>
    /// <para>
    /// <b>返回集合一律是快照</b>（内部已 <c>ToArray()</c>），调用方拿不到内部集合本体；
    /// <c>Node.Children</c> / <c>Node.Components</c> 保持 <c>internal</c>。
    /// </para>
    /// </summary>
    public partial class Node
    {
        // ══════════════════════ 实例：子节点 ══════════════════════

        /// <summary>直接子节点（<b>快照</b>）。</summary>
        public IReadOnlyList<Node> GetChildren() => Children.ToArray();

        /// <summary>直接子节点数量。</summary>
        public int ChildCount => Children.Count;

        /// <summary>按下标取直接子节点；越界返回 null。</summary>
        public Node? GetChildAt(int index)
        {
            if (index < 0 || index >= Children.Count) return null;
            return Children[index];
        }

        // ══════════════════════ 实例：组件 ══════════════════════

        /// <summary>节点上的全部组件（<b>快照</b>，插入序）。</summary>
        public IReadOnlyList<IComponent> GetComponents() => Components.ToArray();

        /// <summary>按类型取全部组件（<b>快照</b>）。</summary>
        public IReadOnlyList<T> GetComponents<T>() where T : class, IComponent
            => Components.GetAll<T>().ToArray();

        /// <summary>是否挂有该类型组件。</summary>
        public bool HasComponent<T>() where T : class, IComponent => Components.Get<T>() != null;

        /// <summary>组件数量。</summary>
        public int ComponentCount => Components.Count;

        /// <summary>挂载一个已构造的组件实例（受 <c>[UniqueComponent]</c> / <c>[OnlyAcceptComponent]</c> 校验）。</summary>
        public void AddComponent(IComponent component)
        {
            if (component == null) throw new ArgumentNullException(nameof(component));
            Components.Add(component);
        }

        /// <summary>清空全部组件（结构重建专用；不校验 <c>[RequiredComponent]</c>）。</summary>
        public void ClearComponents() => Components.Clear();

        // ══════════════════════ 静态：场景级查找与创建（语法糖，委托 Scene） ══════════════════════

        /// <summary>按路径在场景内查找节点（<c>"Player/Weapon"</c>）。</summary>
        public static Node? Find(Scene? scene, string path) => scene?.FindNode(path);

        /// <summary>按名称在场景内查找节点（深度优先首个命中）。</summary>
        public static Node? FindByName(Scene? scene, string name) => scene?.FindNodeByName(name);

        /// <summary>按数字 Id 在场景内查找节点。</summary>
        public static Node? FindById(Scene? scene, long id) => scene?.FindNodeById(id);

        /// <summary>按 Guid 在场景内查找节点。</summary>
        public static Node? FindByGuid(Scene? scene, Guid guid) => scene?.FindNodeByGuid(guid);

        /// <summary>场景内全部节点（<b>快照</b>）。</summary>
        public static IReadOnlyList<Node> All(Scene? scene)
            => scene == null ? Array.Empty<Node>() : scene.GetNodes();

        /// <summary>场景内节点总数。</summary>
        public static int Count(Scene? scene) => scene?.NodeCount ?? 0;

        /// <summary>在场景根下创建节点。</summary>
        public static Node Create(Scene scene, string name)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            return scene.CreateNode(name);
        }

        /// <summary>把已存在的节点挂到场景根下。</summary>
        public static void Attach(Scene scene, Node node)
        {
            if (scene == null) throw new ArgumentNullException(nameof(scene));
            if (node == null) throw new ArgumentNullException(nameof(node));
            scene.AddNode(node);
        }

        /// <summary>遍历场景内全部节点（快照后回调，回调里增删安全）。</summary>
        public static void ForEach(Scene? scene, Action<Node> visitor)
        {
            if (scene == null || visitor == null) return;
            foreach (Node node in scene.GetNodes())
                visitor(node);
        }
    }
}
