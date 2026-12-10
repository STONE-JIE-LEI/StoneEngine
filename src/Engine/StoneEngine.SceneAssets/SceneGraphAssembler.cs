using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.SceneAssets
{
    /// <summary>组合场景装配结果。</summary>
    public sealed class SceneGraphBuildResult
    {
        private readonly Dictionary<SceneGraphNode, Scene> _scenes;
        private readonly List<Scene> _ordered;

        /// <summary>根场景（尚未加入 <c>SceneManager</c>，由调用方 <c>Scenes.Change(root)</c> 接入）。</summary>
        public Scene Root { get; }

        /// <summary>装载告警（缺失子场景被跳过、组件/属性未知等）。</summary>
        public IReadOnlyList<string> Warnings { get; }

        /// <summary>本次实际装配的场景数（含根）。</summary>
        public int SceneCount => _scenes.Count;

        internal SceneGraphBuildResult(Scene root, Dictionary<SceneGraphNode, Scene> scenes,
            List<Scene> ordered, List<string> warnings)
        {
            Root = root;
            _scenes = scenes;
            _ordered = ordered;
            Warnings = warnings;
        }

        /// <summary>按图节点取对应的场景实例；未装配返回 null。</summary>
        public Scene? FindScene(SceneGraphNode node)
            => node != null && _scenes.TryGetValue(node, out var s) ? s : null;

        /// <summary>按图节点取对应场景（找不到抛异常）。</summary>
        public Scene GetScene(SceneGraphNode node)
            => FindScene(node) ?? throw new KeyNotFoundException($"图节点 `{node.PathLabel}` 未参与本次装配。");

        /// <summary>枚举全部已装配场景（前序；父在子之前，与图的前序一致）。</summary>
        public IEnumerable<Scene> EnumerateScenes() => _ordered;
    }

    /// <summary>
    /// 组合场景装配器：把 <see cref="SceneDocumentGraph"/> 变成一棵真实的 <see cref="Scene"/> 实例树。
    /// <para>
    /// <b>调用契约（顺序不可颠倒）</b>：
    /// <code>
    /// var result = new SceneGraphAssembler(registry).Build(game, graph);
    /// game.Scenes.Change(result.Root);   // ← 必须在 Build 之后
    /// </code>
    /// 原因：<c>SceneManager.Add</c> 会拒绝 <c>ParentScene != null</c> 的场景，所以<b>先</b>把子场景用
    /// <c>AddSubScene</c> 挂到父场景上（此时全部场景都还没初始化，<c>AddSubScene</c> 只登记父子关系），
    /// <b>再</b>把整棵树的<b>根</b>交给 <c>SceneManager</c>；根场景 <c>DoInitialize</c> 时会自动级联
    /// 初始化/加载全部子场景。
    /// </para>
    /// <para>
    /// <b>场景工厂</b>：默认产出 <see cref="SceneAssetScene"/>（运行时/Play 用）；
    /// 编辑器传入自己的工厂即可复用同一套经过回归验证的装配逻辑
    /// （避免「运行时一套装配、编辑器又手写一套」两处真相）。
    /// </para>
    /// </summary>
    public sealed class SceneGraphAssembler
    {
        private readonly SceneComponentRegistry _registry;
        private readonly Func<SceneGraphNode, Scene>? _sceneFactory;

        /// <summary>构造装配器。</summary>
        /// <param name="registry">组件工厂注册表（null 用 <see cref="SceneComponentRegistry.Default"/>）。</param>
        /// <param name="sceneFactory">
        /// 自定义场景工厂：按图节点产出场景实例。null 时用默认
        /// （<see cref="SceneAssetScene"/>，并按节点的 <c>DeclaresMainCamera</c>/<c>IsRoot</c> 配置）。
        /// </param>
        public SceneGraphAssembler(SceneComponentRegistry? registry = null,
            Func<SceneGraphNode, Scene>? sceneFactory = null)
        {
            _registry = registry ?? SceneComponentRegistry.Default;
            _sceneFactory = sceneFactory;
        }

        /// <summary>
        /// 按图装配整棵场景树。不修改 <paramref name="graph"/>，不做任何全局状态写入
        /// （唯一例外：默认工厂产出的根场景在初始化时会把自身 <see cref="SceneDocument.UsePhysics"/>
        /// 应用到物理控制器）。
        /// </summary>
        /// <param name="game">宿主游戏。</param>
        /// <param name="graph">组合场景图。</param>
        /// <returns>装配结果（根场景 + 节点↔场景映射 + 告警）。</returns>
        /// <exception cref="ArgumentNullException">game / graph 为 null。</exception>
        /// <exception cref="InvalidOperationException">根场景文件缺失（无场景可运行）。</exception>
        public SceneGraphBuildResult Build(EngineGame game, SceneDocumentGraph graph,
            bool ignoreRootDisabled = false)
        {
            if (game == null) throw new ArgumentNullException(nameof(game));
            if (graph == null) throw new ArgumentNullException(nameof(graph));

            if (graph.Root.IsMissing)
                throw new InvalidOperationException(
                    $"[SceneGraph] 根场景文件缺失，无法装配：{graph.Root.ReferencedPath ?? graph.Root.Document.Name}");

            var warnings = new List<string>(graph.Warnings);

            // 实际参与装配的节点：跳过禁用子树；缺失文件的子场景跳过（连同其子树 —— 文件读不到就没有子引用）。
            var nodes = new List<SceneGraphNode>();
            CollectAssembled(graph.Root, nodes, warnings, ignoreRootDisabled, graph.Root);

            // —— 第一遍：构造全部场景实例（此时不建立父子关系）——
            var scenes = new Dictionary<SceneGraphNode, Scene>(nodes.Count);
            var ordered = new List<Scene>(nodes.Count);
            foreach (var node in nodes)
            {
                var scene = _sceneFactory != null
                    ? _sceneFactory(node)
                    : new SceneAssetScene(game, node.Document, _registry,
                        declaresMainCamera: node.DeclaresMainCamera, isRootScene: node.IsRoot);
                scenes[node] = scene;
                ordered.Add(scene);
            }

            // —— 第二遍：按 Order 升序把子场景挂到各自的父场景上 ——
            foreach (var node in nodes)
            {
                foreach (var child in OrderedChildren(node))
                {
                    if (!scenes.TryGetValue(child, out var childScene)) continue;
                    scenes[node].AddSubScene(childScene);
                }
            }

            return new SceneGraphBuildResult(scenes[graph.Root], scenes, ordered, warnings);
        }

        /// <summary>
        /// 前序收集参与装配的节点。
        /// <para>
        /// ★ 必须在这里检查 <see cref="SceneGraphNode.Enabled"/>：<b>禁用的节点连同整棵子树都跳过</b>。
        /// 这条规则与 <see cref="SceneGraphNode.EnumerateAssembled"/> 是一致的 ——
        /// 早先只让图的枚举剪枝、装配器却直接遍历 <c>Children</c>，导致
        /// 「禁用子场景」在图上生效、在实际场景树里却不生效（文档与实现不符）。
        /// </para>
        /// </summary>
        private static void CollectAssembled(SceneGraphNode node, List<SceneGraphNode> sink, List<string> warnings,
            bool ignoreRootDisabled, SceneGraphNode graphRoot)
        {
            // ★ 聚焦视图（共享子场景标签）必须能显示"被禁用的子场景"：**本次装配的根**无视自身 Enabled，
            //   但它下面的禁用子场景仍然跳过（禁用只影响"是否参与父组合装配"）。
            //   ⚠ 不能拿"沿 Parent 找到的链根"比较：聚焦视图的根在文档图里仍有 Parent（父组合）。
            if (!node.Enabled && !(ignoreRootDisabled && ReferenceEquals(node, graphRoot)))
            {
                if (!node.IsRoot)
                    warnings.Add($"[SceneGraph] 子场景 `{node.PathLabel}` 已禁用，其整棵子树不参与装配。");
                return;
            }

            if (!node.IsRoot && node.IsMissing)
            {
                warnings.Add(
                    $"[SceneGraph] 子场景 `{node.PathLabel}` 文件缺失，已跳过其装配：{node.ReferencedPath}");
                return; // 文件读不到 ⇒ 无子引用，无需递归
            }

            sink.Add(node);

            foreach (var child in OrderedChildren(node))
                CollectAssembled(child, sink, warnings, ignoreRootDisabled: false, graphRoot);
        }

        /// <summary>子节点按 <see cref="SceneGraphNode.Order"/> 升序（同序保持插入顺序，稳定排序）。</summary>
        private static IEnumerable<SceneGraphNode> OrderedChildren(SceneGraphNode node)
            => node.Children.OrderBy(c => c.Order);
    }
}
