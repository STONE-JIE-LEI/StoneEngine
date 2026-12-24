using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Events;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Nodes
{
    /// <summary>
    /// 描述一次待执行的节点树变更（Add/Insert/Remove）。
    /// 仅在 NodeTree 处于遍历期（Update/FixedUpdate/InitializeSubtree 递归）
    /// 时由 Node.AddChild / RemoveChild 等方法生成并放入 NodeTree 延迟队列。
    /// </summary>
    internal readonly struct NodeTreePendingMutation
    {
        public enum Kind { Add, Insert, Remove }
        public readonly Kind Op;
        public readonly Node Parent;
        public readonly Node Child;
        public readonly int Index;
        public readonly string? Path;

        public NodeTreePendingMutation(Kind op, Node parent, Node child, int index = -1, string? path = null)
        {
            Op = op;
            Parent = parent;
            Child = child;
            Index = index;
            Path = path;
        }
    }

    /// <summary>
    /// 节点树：以「根节点 + 子节点递归」组织场景对象，负责每帧递归更新/固定更新整棵子树，
    /// 并在遍历期间对节点的增删进行延迟排队（<see cref="NodeTreePendingMutation"/>）以保证遍历安全。
    /// 同时维护「全部节点缓存列表」（<see cref="GetNodes"/>，脏标记失效重算）。
    /// </summary>
    public class NodeTree : IUpdatableSettings, IUpdatableDriver, IFixedUpdateDriver, IMarkableInvalidate, IEngineDisposable
    {
        private Node _rootNode;

        private bool _enabled;

        private int _updateOrder;

        private NodeCollection _cacheUpdateList = new NodeCollection();

        private bool _isCacheDirty = true;

        // ================================================================
        // 节点树遍历期间的「延迟变更缓冲」：
        // 当 NodeTree 处于 Update / FixedUpdate / InitializeSubtree 遍历中时，
        // 任何 Node.AddChild / RemoveChild（包括由 UI 更新、对象池回收导致的）
        // 都必须缓存到本队列，等待当前遍历帧结束后统一 Drain，
        // 以避免在 List<Node> foreach 期间修改集合引发
        // "Collection was modified; enumeration operation may not execute." 异常。
        // ================================================================
        private readonly List<NodeTreePendingMutation> _pendingMutations = new List<NodeTreePendingMutation>(32);
        private int _traversalDepth;

        /// <summary>当 NodeTree 处于遍历期（Update/FixedUpdate/InitializeSubtree 任何一层递归中）时返回 true。</summary>
        internal bool IsInsideTraversal => _traversalDepth > 0;

        internal void EnqueueMutation(NodeTreePendingMutation mutation) => _pendingMutations.Add(mutation);

        private void EnterTraversal() => System.Threading.Interlocked.Increment(ref _traversalDepth);
        private void LeaveTraversal()
        {
            System.Threading.Interlocked.Decrement(ref _traversalDepth);
            if (_traversalDepth == 0) DrainPendingMutations();
        }

        private void DrainPendingMutations()
        {
            // 反复冲刷直到为空，因为 Drain 本身触发的回调里也可能再排队
            int guard = 64;
            while (_pendingMutations.Count > 0 && guard-- > 0)
            {
                // 复制快照 + 清空原表，保证同一批只处理一次
                var snap = new NodeTreePendingMutation[_pendingMutations.Count];
                _pendingMutations.CopyTo(snap);
                _pendingMutations.Clear();

                for (int i = 0; i < snap.Length; i++)
                {
                    var m = snap[i];
                    try
                    {
                        switch (m.Op)
                        {
                            case NodeTreePendingMutation.Kind.Add when m.Path == null:
                                AddChildDirect(m.Parent, m.Child);
                                break;
                            case NodeTreePendingMutation.Kind.Add:
                                AddChildDirect(m.Parent, m.Path!, m.Child);
                                break;
                            case NodeTreePendingMutation.Kind.Insert when m.Path == null:
                                InsertChildDirect(m.Parent, m.Index, m.Child);
                                break;
                            case NodeTreePendingMutation.Kind.Insert:
                                InsertChildDirect(m.Parent, m.Index, m.Path!, m.Child);
                                break;
                            case NodeTreePendingMutation.Kind.Remove:
                                RemoveChildDirect(m.Parent, m.Child);
                                break;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[NodeTree.DrainPendingMutations] {m.Op} 失败（Parent={m.Parent?.Name}, Child={m.Child?.Name}）：{ex.Message}");
                    }
                }
            }
            if (_pendingMutations.Count > 0)
            {
                System.Diagnostics.Debug.WriteLine($"[NodeTree.DrainPendingMutations] 警告：{_pendingMutations.Count} 项经过 64 次冲刷仍未处理完，可能存在回调循环。已跳过。");
                _pendingMutations.Clear();
            }
        }

        // ── Node 侧 Add/Remove 的「直接执行」版本（跳过 IsInsideTraversal 判定） ──
        private static void AddChildDirect(Node parent, Node child)
            => parent.AddChildInternal(child);
        private static void AddChildDirect(Node parent, string path, Node child)
            => parent.AddChildInternal(path, child);
        private static void InsertChildDirect(Node parent, int index, Node child)
            => parent.InsertChildInternal(index, child);
        private static void InsertChildDirect(Node parent, int index, string path, Node child)
            => parent.InsertChildInternal(index, path, child);
        private static void RemoveChildDirect(Node parent, Node child)
            => parent.RemoveChildInternal(child);

        /// <summary>启用状态变化时触发。</summary>
        public event EventHandler<EventArgs> EnabledChanged;

        /// <summary>更新顺序变化时触发。</summary>
        public event EventHandler<EventArgs> UpdateOrderChanged;

        /// <summary>树根节点（只读容器，子节点即场景对象）。</summary>
        public Node Root 
        {
            get 
            { 
                return _rootNode;
            }
        }

        /// <summary>树所属场景（由根节点解析）。</summary>
        public Scene? OwnerScene 
        { 
            get 
            { 
                return _rootNode.OwnerScene; 
            } 
        }

        /// <summary>是否启用（禁用时 Update/FixedUpdate 直接跳过）。</summary>
        public bool Enabled
        {
            get
            {
                return _enabled;
            }
            set
            {
                _enabled = value;
                OnEnabledChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>更新顺序。</summary>
        public int UpdateOrder
        {
            get
            {
                return _updateOrder;
            }
            set
            {
                _updateOrder = value;
                OnUpdateOrderChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>构造空节点树（根节点名 "Root"）。</summary>
        public NodeTree()
        {
            Node node = new Node()
            { 
                Name = "Root"
            };
            SetRoot(node);
            _enabled = true;
            _updateOrder = 0;
        }       

        /// <summary>构造节点树并绑定所属场景（根节点持有场景引用）。</summary>
        /// <param name="ownerScene">所属场景。</param>
        /// <remarks>
        /// 根节点使用<b>由场景身份派生的稳定 Guid</b>（<see cref="Scene.SkeletonGuid"/> 同源）：
        /// 这样同一场景在不同进程启动时根节点身份一致，存档里的实体才能与骨架对齐。
        /// </remarks>
        public NodeTree(Scene ownerScene)
        {
            Node node = new Node(ownerScene, StoneEngine.Core.NodeGuid.From("SceneRoot", ownerScene.SaveIdentity))
            { 
                Name = "Root"
            };
            SetRoot(node);
            _enabled = true;
            _updateOrder = 0;
        }

        /// <summary>使节点缓存列表失效（下次 <see cref="GetNodes"/> 重新收集）。</summary>
        public void Invalidate()
        {
            _isCacheDirty = true;
        }

        /// <summary>替换树根节点（旧根先卸载内容；新根初始化并订阅）。</summary>
        /// <param name="node">新根节点（只读节点或已有父节点时抛异常）。</param>
        public void SetRoot(Node node)
        {
            if (node == null)
            {
                throw new ArgumentNullException(nameof(node));
            }
            if (node.IsReadOnly)
            {
                throw new InvalidOperationException("Cannot replace the root because it is read-only.");
            }
            if (node.Parent != null)
            {
                node.Parent.RemoveChild(node);
            }
            if (_rootNode != null)
            {
                UnsubscribeNode(_rootNode);
                ((StoneEngine.Core.IUsableContentDriver)_rootNode).UnloadContent();  //将上一个根节点的内容卸载
            }
            
            _rootNode = node;
            ((StoneEngine.Core.IInitializableDriver)_rootNode).Initialize(); //将新的根节点初始化
            SubscribeNode(_rootNode);
            Invalidate();
        }

        /// <summary>在根下创建并添加一个具名节点。</summary>
        /// <param name="name">节点名称。</param>
        /// <returns>新节点。</returns>
        public Node CreateNode(string name)
        {
            Node node = new Node(name);
            Root.AddChild(node);
            return node;
        }

        /// <summary>在根下创建并添加一个具名节点（指定 Id）。</summary>
        /// <param name="name">节点名称。</param>
        /// <param name="id">节点 Id。</param>
        /// <returns>新节点。</returns>
        public Node CreateNode(string name, long id)
        {
            Node node = new Node(name, id);
            Root.AddChild(node);
            return node;
        }

        /// <summary>
        /// 在根下创建并添加一个具名节点（指定<b>稳定 Guid</b>）。
        /// <para>供引擎/场景创建需要跨进程保持身份的骨架节点（同场景重复调用得到同一个 Guid）。</para>
        /// </summary>
        /// <param name="name">节点名称。</param>
        /// <param name="guid">由场景身份派生的稳定 Guid。</param>
        /// <returns>新节点。</returns>
        public Node CreateNode(string name, Guid guid)
        {
            var node = new Node(guid) { Name = name };
            Root.AddChild(node);
            return node;
        }

        /// <summary>在根下指定索引插入节点。</summary>
        /// <param name="index">插入位置。</param>
        /// <param name="node">节点。</param>
        public void InsertNode(int index, Node node)
        {
            Root.InsertChild(index, node);
        }

        /// <summary>在指定路径的父节点下按索引插入节点。</summary>
        /// <param name="index">插入位置。</param>
        /// <param name="path">父节点路径（空则根）。</param>
        /// <param name="node">节点。</param>
        public void InsertNode(int index, string path, Node node)
        {
            Node parent = string.IsNullOrEmpty(path) ? Root : Root.FindChild(path);
            if (parent == null)
            {
                throw new InvalidOperationException($"Parent not found: {path}");
            }
            parent.InsertChild(index, node);
        }

        /// <summary>移除指定节点。</summary>
        /// <param name="node">节点。</param>
        /// <returns>移除成功返回 true。</returns>
        public bool RemoveNode(Node node)
        {
            return Root.RemoveChild(node);
        }

        /// <summary>按名称移除节点（第一个匹配）。</summary>
        /// <param name="name">节点名称。</param>
        /// <returns>被移除节点；未找到返回 null。</returns>
        public Node RemoveNode(string name)
        {
            return RemoveNodeByName(Root, name);
        }

        /// <summary>按 Id 移除节点（第一个匹配）。</summary>
        /// <param name="id">节点 Id。</param>
        /// <returns>被移除节点；未找到返回 null。</returns>
        public Node RemoveNode(long id)
        {
            return RemoveNodeById(Root, id);
        }

        /// <summary>在指定路径的父节点下按名称移除节点。</summary>
        /// <param name="path">父节点路径。</param>
        /// <param name="name">节点名称。</param>
        /// <returns>被移除节点；未找到返回 null。</returns>
        public Node RemoveNode(string path, string name)
        {
            Node parent = string.IsNullOrEmpty(path) ? Root : FindNode(path);
            if (parent == null)
            {
                return null;
            }
            return RemoveNodeByName(parent, name);
        }

        /// <summary>在指定路径的父节点下按 Id 移除节点。</summary>
        /// <param name="path">父节点路径。</param>
        /// <param name="id">节点 Id。</param>
        /// <returns>被移除节点；未找到返回 null。</returns>
        public Node RemoveNode(string path, long id)
        {
            Node parent = string.IsNullOrEmpty(path) ? Root : FindNode(path);
            if (parent == null)
            {
                return null;
            }
            return RemoveNodeById(parent, id);
        }

        /// <summary>按路径查找节点。</summary>
        /// <param name="path">节点路径（/ 分隔）。</param>
        /// <returns>匹配节点或 null。</returns>
        public Node FindNode(string path)
        {
            return Root.FindChild(path);
        }

        /// <summary>按名称深度优先查找节点。</summary>
        /// <param name="name">节点名称。</param>
        /// <returns>匹配节点或 null。</returns>
        public Node FindNodeByName(string name)
        {
            return FindNode(Root, n => n.Name == name);
        }

        /// <summary>按 Id 深度优先查找节点。</summary>
        /// <param name="id">节点 Id。</param>
        /// <returns>匹配节点或 null。</returns>
        public Node FindNodeById(long id)
        {
            return FindNode(Root, n => n.Id == id);
        }

        /// <summary>按 Guid 深度优先查找节点。</summary>
        /// <param name="guid">节点 Guid。</param>
        /// <returns>匹配节点或 null。</returns>
        public Node FindNodeByGuid(Guid guid)
        {
            return FindNode(Root, n => n.Guid == guid);
        }

        /// <summary>返回整棵树的全部节点（缓存列表，失效时重算；外部只读）。</summary>
        /// <returns>全部节点集合（前序遍历）。</returns>
        public IReadOnlyCollection<Node> GetNodes()
        {
            if (_isCacheDirty)
            {
                _cacheUpdateList.Clear();
                CollectNodes(_rootNode);
                _isCacheDirty = false;
            }
            // 返回只读列表，防止外部修改
            return _cacheUpdateList.AsReadOnly();
        }

        /// <summary>清空整棵树：销毁当前根并新建空根。</summary>
        public void Clear()
        {
            if (_rootNode != null)
            {
                UnsubscribeNode(_rootNode);
                ((StoneEngine.Core.IEngineDisposable)_rootNode).Dispose();
            }
            _rootNode = new Node();
            SubscribeNode(_rootNode);
            Invalidate();
        }
        
        /// <summary>递归更新整棵子树（应用节点时间缩放；遍历期修改自动延迟）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "整棵子树的逐帧递归驱动入口，只能由引擎场景更新链调用。脚本请用 Script.OnUpdate。")]
        void IUpdatableDriver.Update(GameTime gameTime) => UpdateTree(gameTime, 1f);

        /// <summary>
        /// 场景更新链入口：<paramref name="baseTimeScale"/> 是已经乘入 <paramref name="gameTime"/> 的场景/子场景
        /// 时间缩放链乘积。NodeTree 在此基础上继续累计节点层级缩放，并在驱动每个节点前通过
        /// <see cref="ITimeScaleAware"/> 把「真实时间 → 本节点有效时间」的完整因子通知给组件。
        /// </summary>
        internal void Update(GameTime gameTime, float baseTimeScale) => UpdateTree(gameTime, baseTimeScale);

        private void UpdateTree(GameTime gameTime, float baseTimeScale)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Nodes.NodeTree.Update",
                EngineBottomCategory.UpdateLoop,
                "整棵子树的逐帧递归驱动入口，只能由引擎场景更新链调用。脚本请用 Script.OnUpdate。");
            if (!Enabled)
            {
                return;
            }
            EnterTraversal();
            try
            {
                UpdateNodeRecursive(_rootNode, gameTime, gameTime, 1f, SanitizeTimeScale(baseTimeScale));
            }
            finally
            {
                LeaveTraversal();
            }
        }

        /// <summary>递归固定步长更新整棵子树。</summary>
        /// <param name="gameTime">固定步长游戏时间。</param>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "整棵子树的固定步长递归驱动入口，只能由引擎场景更新链调用。脚本请用 Script.OnFixedUpdate。")]
        void IFixedUpdateDriver.FixedUpdate(GameTime gameTime) => FixedUpdateTree(gameTime, 1f);

        /// <summary>场景固定步长更新入口（时间缩放因子口径同 <see cref="Update(GameTime, float)"/>）。</summary>
        internal void FixedUpdate(GameTime gameTime, float baseTimeScale) => FixedUpdateTree(gameTime, baseTimeScale);

        private void FixedUpdateTree(GameTime gameTime, float baseTimeScale)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Nodes.NodeTree.FixedUpdate",
                EngineBottomCategory.UpdateLoop,
                "整棵子树的固定步长递归驱动入口，只能由引擎场景更新链调用。脚本请用 Script.OnFixedUpdate。");
            if (!Enabled)
            {
                return;
            }
            EnterTraversal();
            try
            {
                FixedUpdateNodeRecursive(_rootNode, gameTime, gameTime, 1f, SanitizeTimeScale(baseTimeScale));
            }
            finally
            {
                LeaveTraversal();
            }
        }

        /// <summary>释放节点树（等价清空）。</summary>
        void IEngineDisposable.Dispose()
        {
            Clear();
        }

        protected virtual void OnEnabledChanged(object sender, EventArgs e)
        {
            EnabledChanged?.Invoke(sender, e);
        }

        protected virtual void OnUpdateOrderChanged(object sender, EventArgs e)
        {
            UpdateOrderChanged?.Invoke(sender, e);
        }

        private void UpdateNodeRecursive(Node node, GameTime currentTime, GameTime originalTime,
            float parentTimeScale, float baseTimeScale)
        {
            if (!node.Enabled || node.IsDisposed)
            {
                return;
            }

            float selfFactor = GetSelfTimeFactor(node, parentTimeScale);
            node.CurrentEffectiveTimeScale = baseTimeScale * selfFactor;
            var selfTime = GetSelfTime(node, currentTime, originalTime);

            ((IUpdatableDriver)node).Update(selfTime);

            float childFactor = GetChildTimeFactor(node, parentTimeScale);
            var childTime = GetChildTime(node, currentTime, originalTime);
            // ===== 快照遍历：Children 副本提前拷出 =====
            // 老代码：int count = node.Children.Count; for (int i = 0; i < count; i++) node.Children[i]
            // 问题：
            // ① 遍历中若某个 Update/回调（比如 R 键触发 RecycleAllPooled → ClearAllIdle →
            //   Pool.Clear → node.Dispose → node.Children.Clear()）导致 Children 收缩，
            //   count 是旧快照但 Children[i] 直接越界 → 崩溃。
            // ② 即便收缩没越界，Children[i] 的"顺序含义"也改变（旧 count=5，Children 已被清，
            //   index=0~4 全扔 ArgumentOutOfRange）。
            // 防御：把当前 Children 用 ArrayPool 租用的数组拷贝成局部快照 → 按下标枚举，
            // 递归进入子节点时各自租用独立数组（互不覆盖），用完归还池，避免每帧每节点 new 分配。
            // 另外再对每个 child 做 Enabled/IsDisposed 二次检查，避免池化的幽灵节点被访问。
            int count = node.Children.Count;
            if (count <= 0) return;
            Node[] snap = ArrayPool<Node>.Shared.Rent(count);
            try
            {
                for (int i = 0; i < count; i++) snap[i] = node.Children[i];
                for (int i = 0; i < count; i++)
                {
                    var child = snap[i];
                    if (child == null || child.IsDisposed || !child.Enabled) continue;
                    UpdateNodeRecursive(child, childTime, originalTime, childFactor, baseTimeScale);
                }
            }
            finally
            {
                ArrayPool<Node>.Shared.Return(snap, clearArray: true);
            }
        }

        private void FixedUpdateNodeRecursive(Node node, GameTime currentTime, GameTime originalTime,
            float parentTimeScale, float baseTimeScale)
        {
            if (!node.Enabled || node.IsDisposed)
            {
                return;
            }

            float selfFactor = GetSelfTimeFactor(node, parentTimeScale);
            node.CurrentEffectiveTimeScale = baseTimeScale * selfFactor;
            var selfTime = GetSelfTime(node, currentTime, originalTime);
            ((IFixedUpdateDriver)node).FixedUpdate(selfTime);

            float childFactor = GetChildTimeFactor(node, parentTimeScale);
            var childTime = GetChildTime(node, currentTime, originalTime);
            // 与 Update 相同：ArrayPool 快照 Children，防御池化/Dispose 中对 Children 的修改
            int count = node.Children.Count;
            if (count <= 0) return;
            Node[] snap = ArrayPool<Node>.Shared.Rent(count);
            try
            {
                for (int i = 0; i < count; i++) snap[i] = node.Children[i];
                for (int i = 0; i < count; i++)
                {
                    var child = snap[i];
                    if (child == null || child.IsDisposed || !child.Enabled) continue;
                    FixedUpdateNodeRecursive(child, childTime, originalTime, childFactor, baseTimeScale);
                }
            }
            finally
            {
                ArrayPool<Node>.Shared.Return(snap, clearArray: true);
            }
        }

        private GameTime GetSelfTime(Node node, GameTime currentTime, GameTime originalTime)
        {
            if (node.TimeScaleMode == TimeScaleMode.Absolute)
            {
                return originalTime;
            }

            if (node.TimeScale == 1.0f)
            {
                return currentTime;
            }

            var elapsed = currentTime.ElapsedGameTime * node.TimeScale;
            return new GameTime(currentTime.TotalGameTime, elapsed);
        }

        /// <summary>
        /// 与 <see cref="GetSelfTime"/> 完全同口径的「本节点自身时间因子」：相对传入 NodeTree 的时间，
        /// 不含场景基因子（场景因子由 Scene/SceneManager 作为 baseTimeScale 传入）。
        /// Absolute 丢弃祖先节点因子并忽略自身 TimeScale；其余模式为 parentFactor × node.TimeScale。
        /// </summary>
        private static float GetSelfTimeFactor(Node node, float parentFactor)
        {
            if (node.TimeScaleMode == TimeScaleMode.Absolute) return 1f;
            return parentFactor * node.TimeScale;
        }

        /// <summary>与 <see cref="GetChildTime"/> 完全同口径的「传给子节点的时间因子」。</summary>
        private static float GetChildTimeFactor(Node node, float parentFactor)
        {
            switch (node.TimeScaleMode)
            {
                case TimeScaleMode.SelfOnly:
                    return parentFactor;
                case TimeScaleMode.Absolute:
                    return 1f;
                default:
                    return GetSelfTimeFactor(node, parentFactor);
            }
        }

        private static float SanitizeTimeScale(float timeScale)
        {
            if (float.IsNaN(timeScale)) return 1f;
            return timeScale < 0f ? 0f : timeScale;
        }

        private GameTime GetChildTime(Node node, GameTime currentTime, GameTime originalTime)
        {
            switch (node.TimeScaleMode)
            {
                case TimeScaleMode.Multiply:
                    return GetSelfTime(node, currentTime, originalTime);
                case TimeScaleMode.SelfOnly:
                    return currentTime;
                case TimeScaleMode.Override:
                    return GetSelfTime(node, currentTime, originalTime);
                case TimeScaleMode.Absolute:
                    return originalTime;
                default:
                    return GetSelfTime(node, currentTime, originalTime);
            }
        }

        private Node FindNode(Node node, Func<Node, bool> predicate)
        {
            if (predicate(node))
            {
                return node;
            }
            foreach (var child in node.Children)
            {
                var result = FindNode(child, predicate);
                {
                    if (result != null) 
                    { 
                        return result; 
                    }
                }
            }
            return null;
        }

        private Node RemoveNodeByName(Node parent, string name)
        {
            foreach (var child in parent.Children)
            {
                if (child.Name == name)
                {
                    parent.RemoveChild(child);
                    return child;
                }
            }
            return null;
        }

        private Node RemoveNodeById(Node parent, long id)
        {
            foreach (var child in parent.Children)
            {
                if (child.Id == id)
                {
                    parent.RemoveChild(child);
                    return child;
                }
            }
            return null;
        }

        private void CollectNodes(Node node)
        {
            // 防御性编程
            if (node == null)
            {
                return;
            }

            // 使用显式的 Stack 存放待处理节点（存放在托管堆上）
            var stack = new Stack<Node>();
            stack.Push(node);

            while (stack.Count > 0)
            {
                var current = stack.Pop();
                _cacheUpdateList.Add(current);

                // 注意：为了保持与原递归相同的遍历顺序（前序），需要逆序压栈。
                // 如果对顺序无要求，直接 foreach 压入即可（顺序会反转，但性能略好）。
                var children = current.Children;
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }

        private void SubscribeNode(Node node)
        {
            node.Children.Added += NodeChildren_Added;
            node.Children.Removed += NodeChildren_Removed;
            foreach (Node child in node.Children)
            {
                SubscribeNode(child);
            }
        }

        private void UnsubscribeNode(Node node)
        {
            node.Children.Added -= NodeChildren_Added;
            node.Children.Removed -= NodeChildren_Removed;
            foreach (Node child in node.Children)
            {
                UnsubscribeNode(child);
            }
        }

        private void NodeChildren_Added(object? sender, NodeCollectionEventArgs e)
        {
            InitializeSubtree(e.Node);
            Invalidate();
            //节点树被修改时，为所有游戏核心组件刷新缓存
            var game = OwnerScene?.Game;
            if (game != null)
            {
                foreach (IMarkableInvalidate markInvComp in game.Components.OfType<IMarkableInvalidate>())
                {
                    markInvComp.Invalidate();
                }
            }
            SubscribeNode(e.Node);  // 为新子节点及其后代订阅
        }

        private void InitializeSubtree(Node node)
        {
            // ── 对象池复用路径 ──
            // 当 Node 是从对象池被 Rent 后重新进入场景，组件的 HasInitializeBeenCalled / HasLoadContentBeenCalled
            // 都是 true，会导致 Components_Added 内部 LoadContent/Initialize 被跳过。
            // 在进入场景树初始化之前，先把这些标记全部清除，即可复用原有 InitializeSubtree 流程正常重跑加载 / 初始化。
            if (node._isPooledReentry)
            {
                node.ResetInitializationMarkersForPooling();
                node._isPooledReentry = false;
            }
            ((StoneEngine.Core.IUsableContentDriver)node).LoadContent(); //先加载内容再初始化
            ((StoneEngine.Core.IInitializableDriver)node).Initialize();
            int count = node.Children.Count;
            for (int i = 0; i < count; i++)
            {
                var child = node.Children[i];
                if (child == null) continue;
                InitializeSubtree(child);
            }
        }

        private void NodeChildren_Removed(object? sender, NodeCollectionEventArgs e)
        {
            // 如果节点已被 Dispose（例如对象池空闲实例被 ClearAllIdle 时显式释放），
            // 则不要再走 UnloadContent / UnsubscribeNode 重复清理，避免空引用或二次 Dispose 事件订阅。
            if (!e.Node.IsDisposed)
            {
                ((StoneEngine.Core.IUsableContentDriver)e.Node).UnloadContent();   //卸载内容
                UnsubscribeNode(e.Node);  // 移除节点前取消订阅
            }
            Invalidate();
            //节点树被修改时，为所有游戏核心组件刷新缓存
            var game = OwnerScene?.Game;
            if (game != null)
            {
                foreach (IMarkableInvalidate markInvComp in game.Components.OfType<IMarkableInvalidate>())
                {
                    markInvComp.Invalidate();
                }
            }
        }
    }
}
