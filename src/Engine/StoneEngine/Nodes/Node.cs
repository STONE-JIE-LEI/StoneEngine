using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Core.Pooling;
using StoneEngine.Events;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Nodes
{
    /// <summary>
    /// 节点类，作为游戏场景中最基本的单位构成的对象。
    /// 支持对象池复用：实现 <see cref="IPoolable"/> 后，可以通过
    /// <c>ObjectPoolManager.Instance.Rent&lt;Node&gt;()</c> 取出，并在生命周期结束后归还，
    /// 避免频繁创建/销毁节点子树导致的 GC 压力。
    /// </summary>
    public partial class Node : IUpdatableSettings, IUpdatableDriver, IFixedUpdateDriver, IInitializable, IInitializableDriver, IUsableContent, IUsableContentDriver, ITimeScaling, IEngineDisposable, IPoolable
    {
        /// <inheritdoc />
        public bool IsInUse { get; set; }

        /// <summary>true 表示本节点正在从池中取出后首次 / 再次进入场景树；池化复用时会在 OnRentedFromPool 里置 true，进入后 InitializeSubtree 置 false。</summary>
        internal bool _isPooledReentry;

        /// <summary>记录节点从对象池被取出的次数，用于调试 / 诊断面板。</summary>
        public int PoolRentCount { get; private set; }
        private Node _parent;

        private ITimeScaling? _previousTimeScaling;

        private float _timeScale = 1.0f;

        private Scene? _ownerScene;

        private List<IDisposable> _eventSubscriptions;  // 懒加载

        /// <summary>
        /// 组件初始化延迟队列：节点尚未进入场景（OwnerScene == null）时，<see cref="Components_Added"/> 进来的组件
        /// 先入此队列而非立即 Initialize/LoadContent；待节点进入场景（作为子节点挂到场景树根，或根节点构造时直接绑定场景）
        /// 时由 <see cref="DrainPendingComponentInits"/> 统一补齐。使「先 AddComponent 再挂场景」与「先挂场景再 AddComponent」
        /// 两种时序都不会因场景未就绪而报错。
        /// </summary>
        private readonly List<IComponent> _pendingComponentInits = new();

        private bool _enabled;

        /// <summary>
        /// Enabled 是否被显式赋值过（场景构建/存档回填/脚本调用）。
        /// ★ InitializeCore 的默认启用只能作用于「未显式设置」的节点：否则 SceneBuilder 写入的
        /// data.Enabled=false 会在节点挂入场景树时被 InitializeSubtree → InitializeCore 无条件覆盖，
        /// 表现为编辑器「启用」复选框改了没用（禁用节点仍更新/渲染）。
        /// </summary>
        private bool _enabledExplicitlySet;

        private int _updateOrder;

        private bool _isReadOnly;

        private bool _disposed;

        /// <summary>本节点是否已被 Dispose。内部/友元程序集用，避免对已 Dispose 节点再次执行 UnloadContent/取消订阅等清理逻辑造成重复释放或空引用。</summary>
        internal bool IsDisposed => _disposed;

        /// <summary>外部（如 RenderManager、自定义节点过滤器）检查节点是否已被 Dispose。</summary>
        public bool IsNodeDisposed => _disposed;

        private TimeScaleMode _scaleMode = TimeScaleMode.Multiply;

        private Transform _transform;

        /// <summary>所属场景（向上递归到根节点解析）；未挂入任何场景时为 null。</summary>
        /// <remarks>
        /// ★ 2026-12-02 修正：getter 内**不得**调用 <c>Initialize/LoadContent/UnloadContent</c>。
        /// 曾误留这三行，导致「读取 OwnerScene」= 「完整初始化本节点」；
        /// 而 <c>Components_Added</c> 在挂载组件时会读 OwnerScene（判断是否已在场景内），
        /// 于是 <c>new TileMap()</c> 在构造期就跑了 <c>TileMap.Initialize()</c>（自动补挂 TileMapRenderer），
        /// 后续再 AddComponent&lt;TileMapRenderer&gt;() 直接撞唯一约束。
        /// 生命周期只应由 <c>Node.Initialize()</c> / 场景挂载链驱动。
        /// </remarks>
        public Scene? OwnerScene
        {
            get
            {
                Node root = GetRoot();
                return root == this ? _ownerScene : root.OwnerScene;
            }
        }

        /// <summary>节点名称（在同级子节点中用于路径查找）。</summary>
        public string Name { get; set; }

        /// <summary>节点 Id（可由用户自定义，用于按 Id 检索）。</summary>
        [StoneEngine.Core.SceneProperty(Category = "Node", Label = "ID", Order = 1)]
        public long Id { get; set; }

        /// <summary>
        /// 节点全局唯一标识（构造时生成，不可变）。
        /// 存档加载时可通过受保护构造函数注入存档中的 Guid，以保持跨对象引用有效。
        /// </summary>
        public Guid Guid { get; private protected set; }

        /// <summary>
        /// 父节点。赋值会触发从旧父摘除并挂到新父（读写属性版 AddChild/RemoveChild）。
        /// 只读节点抛 <see cref="InvalidOperationException"/>。
        /// </summary>
        public Node Parent 
        { 
            get 
            { 
                return _parent; 
            }
            set
            {
                if (IsReadOnly)
                {
                    throw new InvalidOperationException($"Cannot remove read-only node '{Name}'.");
                }
                if (_parent == value)
                {
                    return;
                }
                if (_parent != null)
                {
                    _parent.RemoveChild(this);
                }
                if (value != null)
                {
                    value.AddChild(this);
                }
            }
        }
        
        /// <summary>是否只读（场景根节点为只读；只读节点禁止移动/移除）。</summary>
        public bool IsReadOnly 
        { 
            get 
            { 
                return _isReadOnly; 
            }
        }

        /// <summary>
        /// 子节点集合（支持路径查找与遍历期安全变更）。
        /// <para>★ 2026-12-01 起为 <c>internal</c>：外部请用
        /// <c>StoneEngine.API.NodeAPI</c>（<c>Children/ChildCount/ChildAt/AddChild/RemoveChild</c>）。</para>
        /// </summary>
        internal NodeCollection Children { get; }

        /// <summary>
        /// 组件集合（支持按类型取用与 [UniqueComponent]/[RequiredComponent] 约束）。
        /// <para>★ 2026-12-01 起为 <c>internal</c>：外部请用
        /// <c>StoneEngine.API.ComponentAPI</c>（<c>Get/GetAll/Has/Add/Remove</c>），
        /// 或节点自身的 <c>AddComponent/GetComponent/RemoveComponent</c>。</para>
        /// </summary>
        internal ComponentCollection Components { get; }

        /// <summary>时间缩放模式（<see cref="TimeScaleMode"/>），切换时触发 <see cref="TimeScaleModeChanged"/>。</summary>
        public TimeScaleMode TimeScaleMode
        {
            get 
            { 
                return _scaleMode; 
            }
            set
            {
                _scaleMode = value;
                OnTimeScaleModeChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>本地时间缩放系数（默认 1.0），修改时触发 <see cref="TimeScaleChanged"/>。</summary>
        public float TimeScale
        {
            get 
            {
                return _timeScale;
            }
            set
            {
                _timeScale = value;
                OnTimeScaleChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 是否启用（禁用节点不更新其组件、不参与渲染收集），修改时触发 <see cref="EnabledChanged"/>。
        /// <para>★ 显式赋值会被记住：初始化/重新挂树不会把 false 悄悄改回 true。</para>
        /// </summary>
        public bool Enabled
        {
            get 
            { 
                return _enabled; 
            }
            set
            {
                _enabledExplicitlySet = true;
                _enabled = value;
                OnEnabledChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>更新顺序（数值越小越先更新），修改时触发 <see cref="UpdateOrderChanged"/>。</summary>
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

        /// <summary>节点 Transform（构造时自动挂载的 [UniqueComponent]，位置/旋转/缩放）。</summary>
        public Transform Transform 
        { 
            get 
            { 
                return _transform; 
            } 
        }

        /// <summary>时间缩放系数变化时触发。</summary>
        public event EventHandler<EventArgs> TimeScaleChanged;

        /// <summary>
        /// 本帧由 <see cref="NodeTree"/> 在驱动前写入的累计有效时间缩放（场景/祖先节点 × 自身，相对真实时间）。
        /// 节点更新时通过 <see cref="ITimeScaleAware"/> 通知组件；默认 1（未参与节点树驱动时）。
        /// </summary>
        internal float CurrentEffectiveTimeScale { get; set; } = 1f;

        /// <summary>时间缩放模式变化时触发。</summary>
        public event EventHandler<EventArgs> TimeScaleModeChanged;

        /// <summary>启用状态变化时触发。</summary>
        public event EventHandler<EventArgs> EnabledChanged;

        /// <summary>更新顺序变化时触发。</summary>
        public event EventHandler<EventArgs> UpdateOrderChanged;

        /// <summary>构造空节点（自动挂载 Transform 组件）。</summary>
        public Node() : this(Guid.NewGuid())
        {
            
        }

        /// <summary>
        /// 构造空节点并指定 Guid（自动挂载 Transform 组件）。
        /// 仅供存档加载等需要保留原标识的场景：<see cref="Guid"/> 是实体跨对象引用的稳定键，
        /// 加载时必须以存档中的 Guid 重建节点，否则引用会失效。
        /// </summary>
        /// <param name="guid">节点唯一标识；传 <see cref="Guid.Empty"/> 表示自动生成。</param>
        public Node(Guid guid)
        {
            Children = new NodeCollection();
            Components = new ComponentCollection(this);
            Name = string.Empty;
            Guid = guid == Guid.Empty ? Guid.NewGuid() : guid;

            //订阅子节点集合相关事件
            Children.Added += Children_Added;
            Children.Removed += Children_Removed;
            //订阅组件集合相关事件
            Components.Added += Components_Added;
            _transform = AddComponent<Transform>();
        }

        /// <summary>构造节点并指定所属场景。</summary>
        /// <param name="scene">所属场景。</param>
        public Node(Scene scene) : this()
        {
            _ownerScene = scene;
            // 基类构造器里 AddComponent<Transform>() 时 _ownerScene 尚为 null（Transform 已入延迟队列），
            // 这里场景绑定完成后立即排空，保证根节点自身组件的初始化不被遗漏。
            DrainPendingComponentInits();
        }

        /// <summary>
        /// 构造节点并同时指定所属场景与 Guid。
        /// <para>
        /// 供引擎骨架使用<b>确定性身份</b>（如场景根节点、自动创建的主相机节点），
        /// 使同一场景在不同进程启动时得到相同的 <see cref="Guid"/>，读档才能与存档实体对齐。
        /// 参见 <see cref="StoneEngine.Core.NodeGuid"/>。
        /// </para>
        /// </summary>
        /// <param name="scene">所属场景。</param>
        /// <param name="guid">节点唯一标识；传 <see cref="Guid.Empty"/> 表示自动生成。</param>
        public Node(Scene scene, Guid guid) : this(guid)
        {
            _ownerScene = scene;
            // 同 Node(Scene)：基类构造器挂 Transform 时 _ownerScene 尚为 null，绑定场景后立即排空延迟队列。
            DrainPendingComponentInits();
        }

        /// <summary>构造具名节点。</summary>
        /// <param name="name">节点名称。</param>
        public Node(string name) : this()
        {
            Name = name;   
        }

        /// <summary>构造具名节点并指定 Id。</summary>
        /// <param name="name">节点名称。</param>
        /// <param name="id">节点 Id。</param>
        public Node(string name, long id) : this()
        {
            Name = name;
            Id = id;
        }

        /// <summary>添加并返回一个新组件（T 需有 public 无参构造）。</summary>
        /// <typeparam name="T">组件类型。</typeparam>
        /// <returns>新组件实例。已立即挂载（Mount）；若节点尚未进入场景，Initialize/LoadContent
        /// 由延迟队列在节点挂入场景时补齐（时序自由：先加组件还是先挂场景均安全）。</returns>
        public T AddComponent<T>() where T : IComponent, new()
        {
            T comp = new T();
            Components.Add(comp);
            return comp;
        }

        /// <summary>按类型获取组件（[UniqueComponent] 类型直接返回唯一实例）。</summary>
        /// <typeparam name="T">组件类型。</typeparam>
        /// <returns>匹配组件；不存在返回 default。</returns>
        public T GetComponent<T>() where T : IComponent
        {
            return Components.Get<T>();
        }

        /// <summary>
        /// 把本节点当作派生类型（<c>TileMap</c> / <c>CanvasNode</c> 等功能节点）。
        /// <para>
        /// 为什么需要：<see cref="GetComponent{T}"/> 约束 <c>IComponent</c>，而功能节点是 <see cref="Node"/> 子类，
        /// 取不到 ⇒ 脚本里只能写 <c>Node is CanvasNode c</c> 的裸强转。本方法给它一个可读的名字，
        /// 顺带避免"忘记判空"。
        /// </para>
        /// </summary>
        public TNode? As<TNode>() where TNode : Node => this as TNode;

        /// <summary>同 <see cref="As{TNode}"/>，但用 <c>bool</c> 表达结果（模式匹配风格）。</summary>
        public bool TryAs<TNode>(out TNode? node) where TNode : Node
        {
            node = this as TNode;
            return node != null;
        }

        /// <summary>移除指定组件（[RequiredComponent] 类型不可移除，返回 false）。</summary>
        /// <param name="component">要移除的组件。</param>
        /// <returns>移除成功返回 true。</returns>
        public bool RemoveComponent(IComponent component)
        {
            Type type = component.GetType();
            if (Attribute.IsDefined(type, typeof(RequiredComponentAttribute)))
            {
                // 检查 RequiredComponent 是否对当前节点生效
                if (ComponentCollection.IsComponentAttributeActiveForNode<RequiredComponentAttribute>(type, this))
                    return false;
            }
            if (Components.Remove(component))
            {
                component.Mount(null);
                return true;
            }
            return false;
        }

        /// <summary>按类型移除组件；[RequiredComponent] 类型抛 <see cref="InvalidOperationException"/>。</summary>
        /// <typeparam name="T">组件类型。</typeparam>
        /// <returns>被移除的组件（未找到返回 default）。</returns>
        public T RemoveComponent<T>() where T : IComponent, new()
        {
            T comp = Components.Get<T>();
            if (comp is not null)
            {
                Type type = comp.GetType();
                if (Attribute.IsDefined(type, typeof(RequiredComponentAttribute)))
                {
                    if (ComponentCollection.IsComponentAttributeActiveForNode<RequiredComponentAttribute>(type, this))
                    {
                        throw new InvalidOperationException($"Component '{type.Name}' is required and cannot be removed from node '{Name}'.");
                    }
                }
                Components.Remove(comp);
            }
            return comp;
        }

        /// <summary>沿父链向上返回根节点（无父时返回自身）。</summary>
        /// <returns>根节点。</returns>
        public Node GetRoot()
        {
            Node current = this;
            while (current.Parent != null)
            {
                current = current.Parent;
            }
            return current;
        }

        // ===================================================================
        // 遍历期安全：当 Node 所属的 NodeTree 正处于 Update/FixedUpdate/InitializeSubtree
        // 递归遍历中时，所有对 Children 集合的写操作必须排队，避免
        // "Collection was modified; enumeration operation may not execute."
        // ===================================================================

        private NodeTree? FindOwningNodeTree()
        {
            // 优先从自身缓存，失败则向上追溯
            Scene? owner = _ownerScene;
            if (owner == null)
            {
                Node? cur = this;
                while (cur != null && cur._ownerScene == null) cur = cur._parent;
                owner = cur?._ownerScene;
            }
            return owner?.Nodes;
        }

        /// <summary>
        /// 把子节点添加到本节点（遍历期内自动入延迟队列，保证遍历安全）。
        /// 子节点已挂于他处时先自动摘除。
        /// </summary>
        /// <param name="child">子节点（只读节点抛 <see cref="InvalidOperationException"/>）。</param>
        public void AddChild(Node child)
        {
            if (child.IsReadOnly)
            {
                throw new InvalidOperationException($"Cannot add read-only node '{child.Name}' as child.");
            }
            var nt = FindOwningNodeTree();
            if (nt != null && nt.IsInsideTraversal)
            {
                nt.EnqueueMutation(new NodeTreePendingMutation(
                    NodeTreePendingMutation.Kind.Add, this, child));
                return;
            }
            AddChildInternal(child);
        }

        /// <summary>NodeTree 延迟队列用：实际执行 AddChild 的逻辑，不做遍历期检查。</summary>
        internal void AddChildInternal(Node child)
        {
            if (child.Parent != null)
            {
                // 调用内部版本避免再次排队
                child._parent.RemoveChildInternal(child);
            }
            Children.Add(child);
        }

        /// <summary>把子节点挂到指定路径（用 / 分隔的节点名路径；路径上的节点不存在时自动创建）。</summary>
        /// <param name="path">目标路径。</param>
        /// <param name="child">子节点。</param>
        public void AddChild(string path, Node child)
        {
            if (child.IsReadOnly)
            {
                throw new InvalidOperationException($"Cannot add read-only node '{child.Name}' as child.");
            }
            if (string.IsNullOrEmpty(path))
            {
                AddChild(child);
                return;
            }

            var nt = FindOwningNodeTree();
            if (nt != null && nt.IsInsideTraversal)
            {
                nt.EnqueueMutation(new NodeTreePendingMutation(
                    NodeTreePendingMutation.Kind.Add, this, child, -1, path));
                return;
            }
            AddChildInternal(path, child);
        }

        internal void AddChildInternal(string path, Node child)
        {
            string[] segments = path.Split('/');
            Node parent = this;
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                if (string.IsNullOrEmpty(seg))
                {
                    continue;
                }

                Node? next = null;
                foreach (var c in parent.Children)
                {
                    if (c.Name == seg)
                    {
                        next = c;
                        break;
                    }
                }
                if (next == null)
                {
                    next = new Node(seg);
                    parent.AddChildInternal(next);
                }
                parent = next;
            }
            parent.AddChildInternal(child);
        }

        /// <summary>在指定索引插入子节点（遍历期内自动入延迟队列）。</summary>
        /// <param name="index">插入位置。</param>
        /// <param name="child">子节点。</param>
        public void InsertChild(int index, Node child)
        {
            if (child.IsReadOnly)
            {
                throw new InvalidOperationException($"Cannot add read-only node '{child.Name}' as child.");
            }
            var nt = FindOwningNodeTree();
            if (nt != null && nt.IsInsideTraversal)
            {
                nt.EnqueueMutation(new NodeTreePendingMutation(
                    NodeTreePendingMutation.Kind.Insert, this, child, index));
                return;
            }
            InsertChildInternal(index, child);
        }

        internal void InsertChildInternal(int index, Node child)
        {
            if (child.Parent != null)
            {
                child._parent.RemoveChildInternal(child);
            }
            Children.Insert(index, child);
        }

        public void InsertChild(int index, string path, Node child)
        {
            if (child.IsReadOnly)
            {
                throw new InvalidOperationException($"Cannot add read-only node '{child.Name}' as child.");
            }
            if (string.IsNullOrEmpty(path))
            {
                InsertChild(index, child);
                return;
            }
            var nt = FindOwningNodeTree();
            if (nt != null && nt.IsInsideTraversal)
            {
                nt.EnqueueMutation(new NodeTreePendingMutation(
                    NodeTreePendingMutation.Kind.Insert, this, child, index, path));
                return;
            }
            InsertChildInternal(index, path, child);
        }

        internal void InsertChildInternal(int index, string path, Node child)
        {
            Node parent = string.IsNullOrEmpty(path) ? this : FindChild(path);
            if (parent == null)
            {
                throw new InvalidOperationException($"Parent node not found: {path}");
            }
            parent.InsertChildInternal(index, child);
        }

        /// <summary>移除直接子节点（遍历期内自动入延迟队列；只读节点抛 <see cref="InvalidOperationException"/>）。</summary>
        /// <param name="child">要移除的子节点。</param>
        /// <returns>移除成功返回 true。</returns>
        public bool RemoveChild(Node child)
        {
            if (child.IsReadOnly)
            {
                throw new InvalidOperationException($"Cannot remove read-only node '{child.Name}'.");
            }
            var nt = FindOwningNodeTree();
            if (nt != null && nt.IsInsideTraversal)
            {
                if (Children.Contains(child)) // 只有在真正存在时才入队
                {
                    nt.EnqueueMutation(new NodeTreePendingMutation(
                        NodeTreePendingMutation.Kind.Remove, this, child));
                    return true;
                }
                return false;
            }
            return RemoveChildInternal(child);
        }

        internal bool RemoveChildInternal(Node child)
        {
            if (Children.Remove(child))
            {
                child._parent = null;
                return true;
            }
            return false;
        }

        /// <summary>按路径移除节点（/ 分隔；空路径或未找到返回 false）。</summary>
        /// <param name="path">节点路径。</param>
        /// <returns>移除成功返回 true。</returns>
        public bool RemoveChild(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;  // 不允许移除自身
            }
            Node target = FindChild(path);
            if (target == null || target == this)
            {
                return false;
            }
            target.RemoveSelf();
            return true;
        }

        /// <summary>按路径查找后代节点（/ 分隔；空路径返回自身；未找到返回 null）。</summary>
        /// <param name="path">节点路径。</param>
        /// <returns>匹配节点或 null。</returns>
        public Node FindChild(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return this;
            }
            string[] segments = path.Split('/');
            Node current = this;
            foreach (string seg in segments)
            {
                if (string.IsNullOrEmpty(seg))
                {
                    continue;
                }
                // 线性查找子节点（可优化为字典缓存，当前按设计保持简单）
                Node child = null;
                foreach (var c in current.Children)
                {
                    if (c.Name == seg)
                    {
                        child = c;
                        break;
                    }
                }
                if (child == null)
                {
                    return null;
                }
                current = child;
            }
            return current;
        }

        /// <summary>判断指定节点是否为本节点的后代（递归搜索，含直接子节点）。</summary>
        /// <param name="node">目标节点。</param>
        /// <returns>是后代返回 true。</returns>
        public bool ContainsChild(Node node)
        {
            // 边界检查：如果传入的节点为 null，肯定不包含
            if (node == null)
            {
                return false;
            }

            // 直接检查当前节点的子节点列表
            foreach (var child in Children)
            {
                if (child == node)
                {
                    return true;          // 找到直接子节点
                }
                if (child.ContainsChild(node))
                {
                    return true; // 递归检查子节点的后代
                }
            }
            return false;
        }

        /// <summary>把本节点从父节点摘除（只读节点抛 <see cref="InvalidOperationException"/>）。</summary>
        public void RemoveSelf()
        {
            if (_isReadOnly)
            {
                throw new InvalidOperationException("Nodes marked as read-only cannot remove themselves.");
            }
            Parent?.RemoveChild(this);
        }

        /// <summary>返回本节点在树中的路径（/ 分隔；根节点返回空字符串）。</summary>
        /// <returns>节点路径。</returns>
        public string GetPath()
        {
            if (Parent == null)
            {
                return string.Empty;
            }
            var segments = new List<string>();
            Node current = this;
            while (current != null)
            {
                if (!string.IsNullOrEmpty(current.Name))
                {
                    segments.Insert(0, current.Name);
                }
                current = current.Parent;
            }
            return string.Join("/", segments);
        }

        /// <summary>
        /// 节点初始化：默认只对未显式设置 Enabled 的节点置 true（见 <see cref="InitializeCore"/>）。子类重写时通常在此：
        /// <list type="bullet">
        /// <item>构建结构：<c>AddComponent / AddChild</c>、设置 Sprite.Texture / RigidBody2D 形状 / 动画 Clip。</item>
        /// <item>设置组件间的事件订阅（如 Animator.Completed 回调）。</item>
        /// </list>
        ///
        /// ⚠️ <b>节点参与对象池（频繁 Rent/Return）时：优先继承 <c>StoneEngine.Nodes.PooledNode2D</c>，
        /// 不要直接重写本方法。</b> PooledNode2D 已提供：
        /// <seealso href="M:StoneEngine.Nodes.PooledNode2D.BuildStructure"/>（结构只构建 1 次，天然防组件叠加）
        /// + <seealso href="M:StoneEngine.Nodes.PooledNode2D.ResetRuntimeState(StoneEngine.Nodes.PooledResetReason)"/>
        /// （池化复用时只复位运行时状态）两套钩子，已避开本方法被 Rent 复用时的所有陷阱。
        ///
        /// <para>若你必须直接继承 Node 并重写 Initialize，请遵守以下规范（否则 120 个对象开始
        /// 假人不可见、组件叠加爆炸，200 个触发 OutOfMemoryException）：</para>
        /// <list type="number">
        /// <item>
        /// <term>永远加「结构守卫」</term>
        /// <description>
        /// 对象池 Rent 会调用 Node 的 <c>ResetInitializationMarkersForPooling</c>，使得本方法在 InitializeSubtree 中被再次执行。
        /// 因此每次 Rent 都不应再 AddComponent/AddChild（会出现同一节点叠加多套 Sprite/RigidBody2D/HP 子节点）。
        /// 正确写法：用组件引用是否为 null 判断：
        /// <code>
        /// public override void Initialize()
        /// {
        ///     base.Initialize();
        ///     if (_bodySprite != null) { /* 仅复位 HP/位置/动画 */ return; }
        ///     _bodySprite = AddComponent&lt;Sprite&gt;();      // 只跑一次
        ///     _body = AddComponent&lt;RigidBody2D&gt;();       // 只跑一次
        ///     /* AddChild(_hpBar) / _animator = AddComponent ... */
        /// }
        /// </code>
        /// </description>
        /// </item>
        /// <item>
        /// <term>不要在 Initialize 里 LoadContent / 字体 FromStream：这些放 LoadContent 或 static shared cache 里。</term>
        /// <description>
        /// 尤其是 <c>FontLoader.LoadBuiltinFont(size,factor)</c>：每个调用都会 new 一个
        /// FontStashSharpFont（解包 ~16MB TTF + 新建多张 2048×2048 RGBA 字形图集），200 次调用就是 GB 级。
        /// 请用 <c>PooledNode2D.LoadSharedBuiltinFont</c> 或自己写 static 字典双检锁。
        /// </description>
        /// </item>
        /// </list>
        /// </summary>
        /// <summary>初始化（<see cref="IInitializable"/> 外部面）：委托 <see cref="InitializeCore"/>。</summary>
        void IInitializable.Initialize() => InitializeCore();

        /// <summary>初始化（内部驱动面）：委托 <see cref="InitializeCore"/>。</summary>
        void IInitializableDriver.Initialize() => InitializeCore();

        /// <summary>
        /// 子类覆写：实现节点初始化逻辑。默认仅对「尚未显式设置 Enabled」的节点启用。
        /// <para>★ 2026-12-16：不能无条件 <c>_enabled = true</c> —— SceneBuilder 在挂树前写入
        /// <c>data.Enabled=false</c>，挂树时 NodeTree.InitializeSubtree 会回调本方法，旧行为会把禁用状态擦掉。</para>
        /// <para>★ 2026-12-02：驱动面 <c>Initialize()</c> 改为显式接口实现 ⇒ 外部 <c>node.Initialize()</c> 编译失败；
        /// 子类请覆写本方法。</para>
        /// </summary>
        protected virtual void InitializeCore()
        {
            if (!_enabledExplicitlySet) _enabled = true;
        }

        /// <summary>
        /// 更新节点：快照「排序后的可更新组件」后逐个调用启用的驱动面组件。由 NodeTree 每帧驱动；禁用节点直接跳过。
        /// <para><b>标注 <see cref="EngineBottomAttribute"/>：</b>本方法是节点树驱动点，
        /// 脚本调用即伪造帧驱动（会与引擎的真实驱动重入）。</para>
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间（已应用节点时间缩放）。</param>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "节点树逐帧驱动点，只能由 NodeTree 调用。脚本请改用 Node.Transform/组件属性 + Script.OnUpdate。")]
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Nodes.Node.Update",
                EngineBottomCategory.UpdateLoop,
                "节点树逐帧驱动点，只能由 NodeTree 调用。脚本请改用 Node.Transform/组件属性 + Script.OnUpdate。");
            if (!Enabled)
            {
                return;
            }
            // ===== 关键修复：快照「排序后的可更新列表」再逐元素调用 =====
            // 老代码：
            //   for (int i = 0; i < Components.GetUpdateOrderedComponents().Count; i++)
            //       var c = Components[i];
            // 这里犯下「取有序 Count 但按无序列表索引」的硬伤：
            // ① GetUpdateOrderedComponents 返回的是 _updateOrderedComponents（按
            //   UpdateOrder 排序后 = [可更新组件 | 其他组件]），它的索引 i 不等于
            //   Components（底层 Items）的索引 i。
            // ② 若 upd.Update() 内部增删了组件，Components.Count 会立即变化，
            //   即便之前 snapshot 过 count 也会在 Components[i] 访问时越界
            //   （就是本次崩溃 ArgumentOutOfRangeException 在 Node.cs#L596 的根因）。
            // ③ 快照成 IComponent[]，再按 ref 顺序检查 Enabled → 不会拿到错组件；
            //   也不会因遍历期增删改而崩溃。
            var ordered = Components.GetUpdateOrderedComponents();
            int n = ordered.Count;
            if (n == 0) return;
            var snapshot = new IComponent[n];
            for (int i = 0; i < n; i++) snapshot[i] = ordered[i];
            // ══════════════════════════════════════════════════════════════════════
            //  两段式驱动（2026-11-30）：
            //    第一段 = 内部驱动面 IUpdatableDriver（引擎组件，internal 接口 + 显式实现，
            //             脚本既看不到类型、也调不到方法）；优先级更高，先跑完。
            //    第二段 = 外部兼容面 IUpdatable（脚本/游戏自定义组件）；行为与内部完全一致，
            //             排序/Enabled 规则也相同，只是排在内部之后。
            //  同一组件若同时实现两者只走内部通道 —— 用 `comp is IUpdatableDriver` 跳过，
            //  不做 bool 掩码（零每帧分配，且不依赖数组长度）。
            // ══════════════════════════════════════════════════════════════════════
            for (int i = 0; i < snapshot.Length; i++)
            {
                var comp = snapshot[i];
                // 组件被 Update 中途移除：置空或 MountNode 链失效，跳过
                if (comp == null) continue;
                if (comp is IUpdatableDriver driver)
                {
                    if (comp is IUpdatableSettings s ? s.Enabled : true)
                    {
                        if (comp is ITimeScaleAware timeScaleAware)
                            timeScaleAware.OnEffectiveTimeScale(CurrentEffectiveTimeScale);
                        driver.Update(gameTime);
                    }
                }
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                var comp = snapshot[i];
                if (comp == null || comp is IUpdatableDriver) continue; // 内部已驱动
                if (comp is IUpdatable external)
                {
                    if (external.Enabled)
                    {
                        if (comp is ITimeScaleAware timeScaleAware)
                            timeScaleAware.OnEffectiveTimeScale(CurrentEffectiveTimeScale);
                        external.Update(gameTime);
                    }
                }
                else if (comp is IUpdateable legacy && legacy.Enabled)
                {
                    // 兼容：MonoGame 组件契约（历史组件仍在用，非本引擎契约）
                    if (comp is ITimeScaleAware timeScaleAware)
                        timeScaleAware.OnEffectiveTimeScale(CurrentEffectiveTimeScale);
                    legacy.Update(gameTime);
                }
            }
        }

        /// <summary>固定步长更新：快照后逐个调用启用的固定步长驱动面组件（物理等固定步长逻辑）。
        /// <para><b>标注 <see cref="EngineBottomAttribute"/>：</b>与 <see cref="Update"/> 同理，属节点树驱动点。</para>
        /// </summary>
        /// <param name="gameTime">固定步长游戏时间。</param>
        [EngineBottom(EngineBottomCategory.UpdateLoop,
            "节点树固定步长驱动点，只能由 NodeTree 调用。脚本请改用组件属性 + Script.OnFixedUpdate。")]
        void IFixedUpdateDriver.FixedUpdate(GameTime gameTime)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Nodes.Node.FixedUpdate",
                EngineBottomCategory.UpdateLoop,
                "节点树固定步长驱动点，只能由 NodeTree 调用。脚本请改用组件属性 + Script.OnFixedUpdate。");
            if (!Enabled)
            {
                return;
            }
            // 同 Update：快照有序列表 → 再遍历，保证 FixedUpdate 里 Dispose/增删
            // 组件也不会抛 ArgumentOutOfRange。
            var ordered = Components.GetUpdateOrderedComponents();
            int n = ordered.Count;
            if (n == 0) return;
            var snapshot = new IComponent[n];
            for (int i = 0; i < n; i++) snapshot[i] = ordered[i];
            // 同 Update：两段式驱动 —— 内部驱动面先跑完，外部兼容面随后（见 Update 的分段说明）。
            for (int i = 0; i < snapshot.Length; i++)
            {
                var comp = snapshot[i];
                if (comp == null) continue;
                if (comp is IFixedUpdateDriver fixedDriver)
                {
                    
                    if (comp is IFixedUpdateableSettings s ? s.Enabled : true)
                    {
                        if (comp is ITimeScaleAware timeScaleAware)
                            timeScaleAware.OnEffectiveTimeScale(CurrentEffectiveTimeScale);
                        fixedDriver.FixedUpdate(gameTime);
                    }
                }
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                var comp = snapshot[i];
                if (comp == null || comp is IFixedUpdateDriver) continue; // 内部已驱动
                if (comp is IFixedUpdatable external)
                {
                    if (external.Enabled)
                    {
                        if (comp is ITimeScaleAware timeScaleAware)
                            timeScaleAware.OnEffectiveTimeScale(CurrentEffectiveTimeScale);
                        external.FixedUpdate(gameTime);
                    }
                }
                else if (comp is IFixedUpdateable legacy && legacy.Enabled)
                {
                    // 兼容：旧的合体契约（Obsolete），新代码请实现 IFixedUpdatable
                    if (comp is ITimeScaleAware timeScaleAware)
                        timeScaleAware.OnEffectiveTimeScale(CurrentEffectiveTimeScale);
                    legacy.FixedUpdate(gameTime);
                }
            }
        }

        /// <summary>加载内容（<see cref="IUsableContent"/> 外部面）：委托 <see cref="LoadContentCore"/>。</summary>
        void IUsableContent.LoadContent() => LoadContentCore();

        /// <summary>卸载内容（<see cref="IUsableContent"/> 外部面）：委托 <see cref="UnloadContentCore"/>。</summary>
        void IUsableContent.UnloadContent() => UnloadContentCore();

        /// <summary>加载内容（内部驱动面）：委托 <see cref="LoadContentCore"/>。</summary>
        void IUsableContentDriver.LoadContent() => LoadContentCore();

        /// <summary>卸载内容（内部驱动面）：委托 <see cref="UnloadContentCore"/>。</summary>
        void IUsableContentDriver.UnloadContent() => UnloadContentCore();

        /// <summary>
        /// 子类覆写：加载节点自身持有的 GPU 资源。默认空实现。
        /// <para>★ 2026-12-03：驱动面 <c>LoadContent()</c> 改为显式接口实现 ⇒ 外部 <c>node.LoadContent()</c> 编译失败。</para>
        /// </summary>
        protected virtual void LoadContentCore()
        {
        }

        /// <summary>子类覆写：卸载节点持有的 GPU 资源。默认空实现。</summary>
        protected virtual void UnloadContentCore()
        {
        }

        /// <summary>记录上一级时间缩放源（NodeTree 挂载时由父节点注入）。</summary>
        /// <param name="previous">上一级时间缩放对象。</param>
        public void SetPreviousTimeScaling(ITimeScaling previous)
        {
            _previousTimeScaling = previous;
        }

        /// <summary>
        /// 计算本节点的「有效时间缩放」：沿父链收集所有节点，按
        /// <see cref="TimeScaleMode"/>（Multiply/SelfOnly/Override/Absolute）从根向下逐级相乘。
        /// </summary>
        /// <returns>相对引擎原始时间的时间因子。</returns>
        public float GetEffectiveTimeScale()
        {
            // 从当前节点向上收集整条链，再从根向下处理（与 NodeTree 递归方向一致）
            var chain = new List<Node>();
            Node current = this;
            while (current != null)
            {
                chain.Add(current);
                current = current.Parent;
            }
            chain.Reverse(); // chain[0] = 根节点，chain[^1] = 当前节点

            float childFactor = 1.0f; // 传给子节点的时间因子（相对引擎原始 dt）
            float selfFactor = 1.0f;  // 当前节点自身的时间因子

            foreach (var node in chain)
            {
                if (node.TimeScaleMode == TimeScaleMode.Absolute)
                {
                    // Absolute：忽略所有父级缩放，自身缩放也不生效（使用引擎原始时间）
                    selfFactor = 1.0f;
                    childFactor = 1.0f; // 子节点也从原始时间开始
                }
                else
                {
                    // 自身时间 = 父传入因子 * 自身 TimeScale
                    selfFactor = childFactor * node.TimeScale;
                    switch (node.TimeScaleMode)
                    {
                        case TimeScaleMode.Multiply:
                        case TimeScaleMode.Override:
                            // 子节点继续在已缩放时间基础上相乘
                            childFactor = selfFactor;
                            break;
                        case TimeScaleMode.SelfOnly:
                            // 自身缩放只影响自己，子节点继续使用传入因子（不乘自身）
                            break;
                    }
                }
            }

            return selfFactor;
        }

        /// <summary>订阅一个事件总线消息（节点 Dispose 时自动退订）。</summary>
        /// <typeparam name="T">事件类型（<see cref="IEvent"/>）。</typeparam>
        /// <param name="handler">处理器。</param>
        /// <returns>退订句柄（Dispose 即退订）。</returns>
        public IDisposable SubscribeEvent<T>(Action<T> handler) where T : IEvent
        {
            _eventSubscriptions ??= new List<IDisposable>();
            var unsub = EventBus.Subscribe(handler);
            _eventSubscriptions.Add(unsub);
            return unsub;
        }

        /// <summary>通过事件总线发布一条消息。</summary>
        /// <typeparam name="T">事件类型（<see cref="IEvent"/>）。</typeparam>
        /// <param name="e">事件实例。</param>
        public void FireEvent<T>(T e) where T : IEvent
        {
            EventBus.Fire(e);
        }   

        /// <summary>
        /// 释放节点：从父摘除、递归释放子节点、卸载内容、释放组件与事件订阅。之后不可再用。
        /// <para>★ 2026-12-03：改为显式接口实现 ⇒ 外部 <c>node.Dispose()</c> 编译失败。
        /// 用户销毁节点的正确入口是 <c>Scene.Nodes.Remove(node)</c> / <c>node.RemoveChild(...)</c>。</para>
        /// </summary>
        void IEngineDisposable.Dispose()
        {
            StoneEngine.Core.ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Nodes.Node.Dispose",
                StoneEngine.Core.EngineBottomCategory.Driver,
                "节点释放入口，只能由节点树移除链/对象池调用。请改用 Scene.Nodes.Remove 或 node.RemoveChild。");
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }
            if (disposing)
            {
                // ===== 关键修复：从父节点安全摘除 =====
                // 若 Dispose（典型路径：ClearAllIdle → Pool.Clear → Dispose 空闲节点）
                // 触发时本节点仍挂在 _parent.Children 下：
                //   - 若 Remove 是在遍历期排队（PendingMutation）但还没 Drain → 下一帧遍历
                //     还会在 parent.Children 看到本节点 → 走到 Index 越界 / 已 Disposed 的节点。
                //   - 若 RemoveChildDirect 已在非遍历期完成 → 快速 path 无副作用。
                // 因此无论当前是否在遍历中，先走 RemoveChild（遍历期会排队，Drain 时再真正摘掉）。
                // 注意：即便 _parent 为 null 也要跳过，不然无意义。
                if (_parent != null)
                {
                    try { _parent.RemoveChild(this); }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"[Node.Dispose] RemoveChild 失败（Name={Name}）：{ex.Message}");
                    }
                }

                // 1. 先释放子节点（每个子节点会递归释放自己的后代）
                foreach (var child in Children.ToList()) // ToList 防止遍历时集合被修改
                {
                    ((StoneEngine.Core.IEngineDisposable)child).Dispose();
                }
                UnloadContentCore();    //卸载内容
                Children.Clear(); // 清空引用

                // 2. 释放组件
                foreach (var component in Components)
                {
                    if (component is IDisposable disposable)
                    {
                        disposable.Dispose();
                    }
                }
                Components.Clear();
                _pendingComponentInits.Clear();   // 延迟队列一并清空，避免 Dispose 后仍持有组件引用

                // 3. 释放事件订阅
                if (_eventSubscriptions != null)
                {
                    foreach (var sub in _eventSubscriptions)
                    {
                        sub.Dispose();
                    }
                    _eventSubscriptions.Clear();
                }
                //取消订阅子节点集合相关事件
                Children.Added -= Children_Added;
                Children.Removed -= Children_Removed;

                //取消订阅组件集合相关事件
                Components.Added -= Components_Added;
                Components.Removed += Components_Removed;
            }
            _disposed = true;
        }

        public void SetReadOnly(bool readOnly)
        {
            _isReadOnly = readOnly;
        }

        protected virtual void OnTimeScaleChanged(object sender, EventArgs e)
        {
            TimeScaleChanged?.Invoke(sender, e);
        }

        protected virtual void OnTimeScaleModeChanged(object sender, EventArgs e)
        {
            TimeScaleModeChanged?.Invoke(sender, e);
        }

        protected virtual void OnEnabledChanged(object sender, EventArgs e)
        {
            EnabledChanged?.Invoke(sender, e);
        }

        protected virtual void OnUpdateOrderChanged(object sender, EventArgs e)
        {
            UpdateOrderChanged?.Invoke(sender, e);
        }

        private void Components_Added(object? sender, ComponentCollectionEventArgs e)
        {
            // ── 1. 依赖检查：[DependsOn] 特性若声明的依赖组件当前不存在，给出明确的顺序警告 ──
            var dependsOnList = (DependsOnAttribute[])Attribute.GetCustomAttributes(e.Component.GetType(), typeof(DependsOnAttribute), inherit: true);
            if (dependsOnList != null && dependsOnList.Length > 0)
            {
                string compTypeName = e.Component.GetType().Name;
                for (int i = 0; i < dependsOnList.Length; i++)
                {
                    var dep = dependsOnList[i];
                    if (dep == null) continue;
                    bool found = false;
                    foreach (var existing in Components)
                    {
                        if (object.ReferenceEquals(existing, e.Component)) continue;
                        if (dep.DependencyType.IsInstanceOfType(existing))
                        {
                            found = true;
                            break;
                        }
                    }
                    if (!found)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"⚠ [Node.Components_Added] 节点 '{Name}' 挂载了 {compTypeName}，" +
                            $"但它声明依赖的 {dep.DependencyType.Name} 还没挂。建议先 AddComponent<{dep.DependencyType.Name}>() " +
                            $"再 AddComponent<{compTypeName}>()，否则可能产生初始化时序问题。");
                        Console.Error.WriteLine(
                            $"[时序警告] 节点\"{Name}\"：{compTypeName} 依赖 {dep.DependencyType.Name}，请先挂载依赖组件再挂载当前组件。");
                    }
                }
            }

            e.Component.Mount(this);

            // ── 2. 延迟初始化队列 ──
            // 节点尚未进入场景（OwnerScene == null）时，组件的 Initialize/LoadContent 必须等到场景就绪，
            // 否则依赖场景上下文的组件（物理/渲染/存档等）会在错误时机初始化而报错。
            // 已处于场景内则立即走完整初始化；否则入队，待进入场景时由 DrainPendingComponentInits 统一补齐。
            if (OwnerScene != null)
            {
                InitializeComponentFully(e.Component);
            }
            else if (!_pendingComponentInits.Contains(e.Component))
            {
                _pendingComponentInits.Add(e.Component);
            }
        }

        /// <summary>
        /// 完成单个组件的「挂载后初始化」全链路：LoadContent → Initialize → 通知进入场景（OnEnteredSceneOwner）。
        /// 无论节点是「已在场景内」即时初始化，还是「延迟队列」排空，都走同一路径，保证调用顺序一致。
        /// </summary>
        private void InitializeComponentFully(IComponent component)
        {
            // 内容加载：两段式（2026-12-03）——先内部驱动面，再外部兼容面；同一实例只驱动一次。
            if (component is StoneEngine.Core.IUsableContentDriver contentDriver)
            {
                contentDriver.LoadContent();
                if (component is Component comp) comp.MarkLoadContentExplicitlyCalled();
            }
            else if (component is IUsableContent usableContent)
            {
                usableContent.LoadContent();
                if (component is Component comp) comp.MarkLoadContentExplicitlyCalled();
            }

            // 初始化：两段式（2026-12-02）
            //   第一段 = 内部驱动面 IInitializableDriver（引擎组件；internal 接口 + 显式实现）
            //   第二段 = 外部兼容面 IInitializable（脚本/游戏自定义组件）
            //   同一实例只驱动一次：实现内部面即跳过外部面。
            if (component is StoneEngine.Core.IInitializableDriver initDriver)
            {
                initDriver.Initialize();
                if (component is Component comp) comp.MarkInitializeExplicitlyCalled();
            }
            else if (component is IInitializable initializable)
            {
                initializable.Initialize();
                if (component is Component comp) comp.MarkInitializeExplicitlyCalled();
            }

            NotifyComponentSceneOwnerEntered(component);
        }

        /// <summary>
        /// 排空组件延迟初始化队列：节点进入场景时调用，把「场景就绪前 AddComponent 进来的组件」按挂载顺序补齐
        /// LoadContent + Initialize + 进入场景通知。先复制后清空，避免组件 Initialize 内部再 AddComponent 造成的重入修改。
        /// </summary>
        private void DrainPendingComponentInits()
        {
            if (_pendingComponentInits.Count == 0) return;
            var pending = _pendingComponentInits.ToArray();
            _pendingComponentInits.Clear();
            foreach (var comp in pending)
            {
                InitializeComponentFully(comp);
            }
        }

        /// <summary>当组件（Component 基类 或 不继承 Component 的独立组件如 RigidBody2D）首次进入有 OwnerScene 的节点树时，统一分发通知。</summary>
        private static void NotifyComponentSceneOwnerEntered(IComponent component)
        {
            if (component == null) return;
            try
            {
                if (component is Component comp)
                {
                    comp.OnEnteredSceneOwner();
                    comp.SceneOwnerNotificationSent = true;   // 标记已分发，避免子树挂入时重复触发
                }
                else
                {
                    // StoneEngine.Physics 是独立 DLL（FunctionalModules/StoneEngine.Physics），
                    // 主项目 StoneEngine 不直接引用它以避免循环依赖。用反射弱调用 RigidBody2D.NotifySceneOwnerAvailable()。
                    var mi = component.GetType().GetMethod("NotifySceneOwnerAvailable", Type.EmptyTypes);
                    if (mi != null && mi.ReturnType == typeof(void) && mi.GetParameters().Length == 0)
                    {
                        mi.Invoke(component, null);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[Node.NotifyComponentSceneOwnerEntered] 组件 {component.GetType().Name} 的场景进入通知失败：{ex.Message}");
            }
        }

        /// <summary>递归遍历本节点 + 所有后代节点，对每个组件触发一次"进入 Scene"通知。用于父节点 AddChild 进入有 OwnerScene 的子树时对组件补注册。</summary>
        private void NotifySubtreeSceneOwnerAvailable()
        {
            if (OwnerScene == null) return;

            // ① 先排空本节点的延迟初始化队列：这些组件是"节点尚未进场景时 AddComponent"进来的，
            //    必须先 LoadContent + Initialize 再 OnEnteredSceneOwner，顺序不能反（InitializeComponentFully 内部已含通知）。
            DrainPendingComponentInits();

            // ② 对已在场景内完成初始化、但本次"子树挂入"仍需重新登记外部系统的组件，补发一次场景进入通知。
            //    （刚排空的组件已在 InitializeComponentFully 内发过，用 SceneOwnerNotificationSent 去重避免重复）
            foreach (var c in Components)
            {
                if (c is Component comp && comp.SceneOwnerNotificationSent) continue;
                NotifyComponentSceneOwnerEntered(c);
            }

            foreach (var child in Children)
            {
                child.NotifySubtreeSceneOwnerAvailable();
            }
        }

        private void Components_Removed(object? sender, ComponentCollectionEventArgs e)
        {
            _pendingComponentInits.Remove(e.Component);
            if(e.Component is IUsableContent usableContent)
            {
                usableContent.UnloadContent();
            }
        }

        private void Children_Added(object? sender, NodeCollectionEventArgs e)
        {
            e.Node._parent = this;
            e.Node.SetPreviousTimeScaling(this);
            // 父节点已在 Scene 中（OwnerScene != null），子节点首次进入 Scene：
            // 递归通知子节点整棵子树上所有组件 → 外部系统（Physics 等）可重新尝试注册。
            if (OwnerScene != null)
            {
                try { e.Node.NotifySubtreeSceneOwnerAvailable(); } catch { /* 防御性吞异常，不影响父子关系 */ }
            }
        }

        private void Children_Removed(object? sender, NodeCollectionEventArgs e)
        {

        }

        // =====================================================
        // 对象池支持：IPoolable + 辅助方法
        // =====================================================

        /// <summary>
        /// 当本节点从对象池取出时调用。默认行为：
        /// · 重置 Parent、Enabled、TimeScale、UpdateOrder
        /// · 标记 <c>_isPooledReentry = true</c>，便于 NodeTree.InitializeSubtree 在重挂载时补跑 LoadContent + Initialize
        /// · 重置组件的 HasInitializeBeenCalled / HasLoadContentBeenCalled 标记（允许二次初始化流程重放）
        /// </summary>
        public virtual void OnRentedFromPool()
        {
            PoolRentCount++;
            _isPooledReentry = true;
            // ── 节点自身状态复位 ──
            _parent = null;
            _previousTimeScaling = null;
            _timeScale = 1.0f;
            _scaleMode = TimeScaleMode.Multiply;
            _enabled = true;
            _enabledExplicitlySet = false; // 借出后恢复「默认启用」，仍允许调用方在挂树前显式禁用
            _updateOrder = 0;

            // ── 组件复位：允许 Components_Added 再次触发 LoadContent / Initialize ──
            ResetComponentsForPoolingRecursive(initializing: false);
        }

        /// <summary>
        /// 归还到池时调用。执行顺序必须严格遵循：
        /// ① 先标记节点禁用 + 复位所有组件 Enabled=false → 让 RigidBody2D/Sprite 等走 OnDisable 从物理/渲染系统注销；
        ///   （此时 _parent 仍指向父节点，OwnerScene 仍可向上查找到 → PhysicsController 能定位 binding 并 World.Remove(Body)）
        /// ② 再从父节点摘除 → 触发 UnloadContent 与事件解绑（摘除后 OwnerScene 丢失，必须放到后面）
        /// 
        /// 若顺序反了（先 RemoveChild），则节点立即脱离父链 → OwnerScene 递归返回 null →
        /// RigidBody2D.TryUnregisterFromScenePhysics 重新查表拿不到 binding → World.Remove(Body) 静默跳过 →
        /// Body 仍在 World.BodyList 里参与求解 → 碰撞体残留、空节点抖动、内存泄漏。
        /// </summary>
        public virtual void OnReturnedToPool()
        {
            // ① 立即禁用节点自身，保证当前帧即便节点还在 Children 快照里
            // 也会被 UpdateNodeRecursive 第一行的 Enabled 判断跳过，不会再跑用户逻辑/物理更新。
            _enabled = false;
            _enabledExplicitlySet = true; // 归还态保持禁用，直到下次 Rent 才恢复默认启用

            // ② 先复位组件（触发 Enabled=false → 组件自行从外部系统注销）。
            //    **必须在 RemoveChild 之前**（否则 OwnerScene 丢失导致注销查不到 Scene 绑定）。
            ResetComponentsForPoolingRecursive(initializing: true);

            // ③ 再从父节点摘除（统一走 RemoveChild 公共入口 → 遍历期内会自动进入 NodeTree 延迟队列）
            //    摘除后 NodeChildren_Removed 会走 UnloadContent / UnsubscribeNode，
            //    让渲染等剩余系统彻底停止引用本节点。
            if (_parent != null)
            {
                var parent = _parent;
                parent.RemoveChild(this); // 走公共 RemoveChild：遍历期排队；非遍历期同步执行
                // 若 RemoveChild 排队了，_parent 仍指向 parent；Drain 内部 RemoveChildInternal 会清为 null。
                // Rent 时再被 AddChild 会先从旧 parent 安全摘掉。
            }

            // 重置运行时字段
            _previousTimeScaling = null;
            // 注意：_ownerScene 不清空 —— 若 Remove 是同步执行，Children.Removed 已经清空；
            // 如果是延迟到 Drain，则 Drain 时清空。这里不再手动清，避免影响 FindOwningNodeTree
            // 判定（只要还有父 / OwnerScene 指针，RemoveChild 就能正确排入对应 NodeTree 的队列）。
        }

        /// <summary>
        /// 递归为整棵节点子树的组件清除初始化标记，使 Components_Added 在二次进入场景时能重新执行 LoadContent / Initialize。
        /// 对于已挂载的组件（MountNode == this），我们不调用 Mount 再次触发，而是直接在复用时通过 OnEnteredSceneOwner 补走一次。
        ///
        /// ===== 归还时（initializing=true）额外保证 2 条：
        /// 1) 所有实现 IRenderable 的组件（Sprite / Text / Light 等）Visible=false：
        ///    RenderManager 只看 IRenderable.Visible，不检查 MountNode.Enabled/IsDisposed。
        ///    如果只把 Node.Enabled=false 而组件 Visible 仍为 true，场景中会出现
        ///    "节点逻辑已死但画面还在"的视觉残留（用户报告的 bug ①②：
        ///    全部归还 / 清空池后假人仍然在场景中显示）。
        /// 2) 递归整棵子树（父→子深度优先）：子节点也走同一套 Visible/Enabled 复位，
        ///    保证 HP 血条子节点、伤害数字文本子节点等一并立即从屏幕消失。
        /// </summary>
        private void ResetComponentsForPoolingRecursive(bool initializing)
        {
            foreach (var comp in Components)
            {
                // —— 1. 渲染项显隐开关（Enabled 之外，必须同步 Visible，
                //       否则 RenderManager 仍会收集它并提交到 GPU）——
                // 注意：StoneEngine 核心项目（Node 所在）不直接引用 StoneEngine.Rendering，
                //       因此用反射 + "bool Visible { get; set; }" 约定式开关。
                //       StoneEngine.Rendering.IRenderable<T>.Visible 与 这个属性同名字段，
                //       约定即命中。任何 Sprite/Text/Light 组件都满足。
                try
                {
                    var visProp = comp.GetType().GetProperty("Visible",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                    if (visProp != null && visProp.CanWrite && visProp.PropertyType == typeof(bool))
                    {
                        visProp.SetValue(comp, value: !initializing); // 归还=false, 借出=true
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[Node.ResetComponentsForPoolingRecursive] 组件 {comp.GetType().Name} Visible 切换失败：{ex.Message}");
                }

                if (comp is Component c)
                {
                    // 先强制置 false/true，等待下次挂载或 OnEnteredSceneOwner 再自动补跑
                    // 会触发 OnEnabledChanged → OnEnable/OnDisable，组件自行注销外部系统（Physics/Render/Animation）
                    c.Enabled = initializing ? false : true;
                }
                else
                {
                    // 对于非继承自 Component 的自定义组件（典型：StoneEngine.Physics.RigidBody2D），
                    // 通过反射写入 Enabled 属性，触发其 OnDisable → TryUnregisterFromScenePhysics → World.Remove(Body)，
                    // 否则归还节点后刚体仍停留在物理世界里继续参与求解、引起抖动/穿透和泄漏。
                    // 失败时写 Debug 输出，不抛异常保证池化流程不中断。
                    try
                    {
                        var prop = comp.GetType().GetProperty("Enabled", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                        if (prop != null && prop.CanWrite && prop.PropertyType == typeof(bool))
                        {
                            prop.SetValue(comp, initializing ? false : true);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"[Node.ResetComponentsForPoolingRecursive] 组件 {comp.GetType().Name} Enabled 切换失败：{ex.Message}");
                    }
                }
                if (comp is IPoolable p)
                {
                    if (initializing) p.OnReturnedToPool();
                    else p.OnRentedFromPool();
                }
            }

            // 整棵子树：与本节点保持同样的 Visible/Enabled 状态复位顺序
            // （无论 initializing 还是 !initializing 都要递归来避免 HP 条残留）
            int childCount = Children.Count;
            for (int i = 0; i < childCount; i++)
            {
                var ch = Children[i];
                if (ch == null) continue;
                try { ch.ResetComponentsForPoolingRecursive(initializing); }
                catch (Exception ex)
                { System.Diagnostics.Debug.WriteLine($"[Node.ResetComponentsForPoolingRecursive] 子节点 {ch.Name} 复位失败：{ex.Message}"); }
            }
        }

        /// <summary>
        /// 池化节点再次进入场景后，将「组件初始化标记」重置。
        /// NodeTree.InitializeSubtree 在检测到 <c>_isPooledReentry</c> 后会调用本方法，
        /// 确保 Components_Added 路径中的 LoadContent/Initialize 再次生效（否则 HasInitializeBeenCalled=true 会被 Lazy 逻辑视为已初始化而跳过）。
        /// </summary>
        internal void ResetInitializationMarkersForPooling()
        {
            foreach (var comp in Components)
            {
                if (comp is Component c)
                {
                    // 使用内部可访问方法清掉显式调用标记：让 LoadContent/Initialize 在进入场景时再执行一次。
                    c.ResetInitializationMarkersForPooling();
                }
            }
            foreach (var child in Children)
            {
                child.ResetInitializationMarkersForPooling();
            }
        }
    }
}
