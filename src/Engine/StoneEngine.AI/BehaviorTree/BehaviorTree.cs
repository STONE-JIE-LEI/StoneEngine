using System;
using System.Collections.Generic;

namespace StoneEngine.AI.BehaviorTree
{
    /// <summary>行为树节点执行结果。</summary>
    public enum BTStatus
    {
        /// <summary>仍在执行：父节点应立即停止本帧推进并保持运行游标，下一帧从该节点继续。</summary>
        Running = 0,
        /// <summary>成功完成。</summary>
        Success = 1,
        /// <summary>失败。</summary>
        Failure = 2,
    }

    /// <summary>
    /// 行为树执行上下文：黑板、本帧步长与用户数据。
    /// 每次 <see cref="BehaviorTreeInstance.Tick"/> 都会把实例的 <see cref="Blackboard"/>、步长与 UserData 同步进来。
    /// </summary>
    public sealed class BTContext
    {
        private Blackboard _blackboard = new Blackboard();

        /// <summary>创建上下文（默认使用一块新黑板，DeltaTime=0，UserData=null）。</summary>
        public BTContext() { }

        /// <summary>创建上下文。</summary>
        /// <param name="blackboard">黑板；null 时新建一块。</param>
        /// <param name="deltaTime">本帧步长（秒）。</param>
        /// <param name="userData">用户数据。</param>
        public BTContext(Blackboard? blackboard, float deltaTime = 0f, object? userData = null)
        {
            _blackboard = blackboard ?? new Blackboard();
            DeltaTime = deltaTime;
            UserData = userData;
        }

        /// <summary>黑板（不可为 null；赋 null 会归一为一块新黑板）。</summary>
        public Blackboard Blackboard
        {
            get => _blackboard;
            set => _blackboard = value ?? new Blackboard();
        }

        /// <summary>本帧步长（秒）；由 <see cref="BehaviorTreeInstance.Tick"/> 写入。</summary>
        public float DeltaTime { get; set; }

        /// <summary>用户数据（任意对象；节点可通过它访问宿主上下文，例如 AI 组件或实体引用）。</summary>
        public object? UserData { get; set; }
    }

    /// <summary>
    /// 行为树节点基类。子类覆写 <see cref="Tick"/> 实现执行逻辑，按需覆写 <see cref="Reset"/> 清理跨帧状态。
    /// <para>
    /// 约定：节点返回 <see cref="BTStatus.Running"/> 时必须自行保留跨帧状态（如 Sequence 的当前子节点下标、
    /// Wait 的已等待时长）；返回 Success/Failure 后再次进入视为一次新的执行。
    /// </para>
    /// </summary>
    public abstract class BTNode
    {
        /// <summary>节点名称（调试/编辑用，不参与执行语义）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>执行一次本节点。</summary>
        /// <param name="context">执行上下文（不可为 null）。</param>
        /// <returns>节点执行结果。</returns>
        public abstract BTStatus Tick(BTContext context);

        /// <summary>重置节点及其子节点的跨帧状态（供整树复用/重新开始）；默认空实现。</summary>
        public virtual void Reset() { }
    }

    /// <summary>
    /// 组合节点基类：按顺序持有子节点。
    /// 子节点列表可通过 <see cref="Children"/> 增删，或在构造时传入。
    /// </summary>
    public abstract class BTComposite : BTNode
    {
        private List<BTNode> _children = new List<BTNode>();

        /// <summary>创建空组合节点。</summary>
        protected BTComposite() { }

        /// <summary>创建组合节点。</summary>
        /// <param name="name">节点名（可空）。</param>
        /// <param name="children">子节点序列（可空）。</param>
        protected BTComposite(string? name, IEnumerable<BTNode>? children)
        {
            Name = name ?? string.Empty;
            if (children != null) _children.AddRange(children);
        }

        /// <summary>子节点列表（按执行顺序）；可整体赋值（null 归一为空列表）或就地增删。</summary>
        public List<BTNode> Children
        {
            get => _children;
            set => _children = value ?? new List<BTNode>();
        }

        /// <summary>追加一个子节点（null 被忽略）；返回自身便于链式构造。</summary>
        /// <param name="child">子节点。</param>
        public BTComposite Add(BTNode child)
        {
            if (child != null) _children.Add(child);
            return this;
        }

        /// <summary>依次重置全部子节点。</summary>
        protected void ResetChildren()
        {
            List<BTNode> children = _children;
            for (int i = 0; i < children.Count; i++) children[i]?.Reset();
        }
    }

    /// <summary>
    /// 选择器（Selector / Fallback）：按顺序执行子节点，遇 <see cref="BTStatus.Running"/> 则停并记住该子节点，
    /// 下一帧从它继续；子节点成功则选择器成功，全部失败则失败。
    /// <para>
    /// 子节点 Running 时不会重新执行它之前的兄弟节点；选择器完成（成功或全部失败）后回到第一个子节点，
    /// 并重置全部子节点，使下一次进入是一次全新执行。空子节点列表返回 Failure。
    /// </para>
    /// </summary>
    public sealed class BTSelector : BTComposite
    {
        private int _currentIndex;

        /// <summary>创建空选择器。</summary>
        public BTSelector() { }

        /// <summary>创建选择器并依次加入子节点。</summary>
        /// <param name="children">子节点（按顺序）。</param>
        public BTSelector(params BTNode[] children) : base(null, children) { }

        /// <summary>创建选择器并依次加入子节点。</summary>
        /// <param name="children">子节点（按顺序）。</param>
        public BTSelector(IEnumerable<BTNode> children) : base(null, children) { }

        /// <summary>创建带名称的选择器并依次加入子节点。</summary>
        /// <param name="name">节点名。</param>
        /// <param name="children">子节点（按顺序）。</param>
        public BTSelector(string name, params BTNode[] children) : base(name, children) { }

        /// <summary>追加子节点并返回自身（链式构造）。</summary>
        /// <param name="child">子节点。</param>
        public new BTSelector Add(BTNode child)
        {
            base.Add(child);
            return this;
        }

        /// <inheritdoc/>
        public override BTStatus Tick(BTContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            List<BTNode> children = Children;
            if (children.Count == 0) { _currentIndex = 0; return BTStatus.Failure; }
            if (_currentIndex < 0 || _currentIndex >= children.Count) _currentIndex = 0;

            for (int i = _currentIndex; i < children.Count; i++)
            {
                BTNode? child = children[i];
                BTStatus status = child == null ? BTStatus.Failure : child.Tick(context);
                if (status == BTStatus.Running)
                {
                    _currentIndex = i;
                    return BTStatus.Running;
                }
                if (status == BTStatus.Success)
                {
                    _currentIndex = 0;
                    ResetChildren();
                    return BTStatus.Success;
                }
            }

            _currentIndex = 0;
            ResetChildren();
            return BTStatus.Failure;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _currentIndex = 0;
            ResetChildren();
        }
    }

    /// <summary>
    /// 顺序器（Sequence）：按顺序执行子节点，遇 <see cref="BTStatus.Running"/> 则停并记住该子节点，
    /// 下一帧从它继续；子节点失败则顺序器失败，全部成功则成功。
    /// <para>
    /// 子节点 Running 时不会重新执行它之前的兄弟节点；顺序器完成（全部成功或某个失败）后回到第一个子节点，
    /// 并重置全部子节点，使下一次进入是一次全新执行。空子节点列表返回 Success。
    /// </para>
    /// </summary>
    public sealed class BTSequence : BTComposite
    {
        private int _currentIndex;

        /// <summary>创建空顺序器。</summary>
        public BTSequence() { }

        /// <summary>创建顺序器并依次加入子节点。</summary>
        /// <param name="children">子节点（按顺序）。</param>
        public BTSequence(params BTNode[] children) : base(null, children) { }

        /// <summary>创建顺序器并依次加入子节点。</summary>
        /// <param name="children">子节点（按顺序）。</param>
        public BTSequence(IEnumerable<BTNode> children) : base(null, children) { }

        /// <summary>创建带名称的顺序器并依次加入子节点。</summary>
        /// <param name="name">节点名。</param>
        /// <param name="children">子节点（按顺序）。</param>
        public BTSequence(string name, params BTNode[] children) : base(name, children) { }

        /// <summary>追加子节点并返回自身（链式构造）。</summary>
        /// <param name="child">子节点。</param>
        public new BTSequence Add(BTNode child)
        {
            base.Add(child);
            return this;
        }

        /// <inheritdoc/>
        public override BTStatus Tick(BTContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            List<BTNode> children = Children;
            if (children.Count == 0) { _currentIndex = 0; return BTStatus.Success; }
            if (_currentIndex < 0 || _currentIndex >= children.Count) _currentIndex = 0;

            for (int i = _currentIndex; i < children.Count; i++)
            {
                BTNode? child = children[i];
                BTStatus status = child == null ? BTStatus.Failure : child.Tick(context);
                if (status == BTStatus.Running)
                {
                    _currentIndex = i;
                    return BTStatus.Running;
                }
                if (status == BTStatus.Failure)
                {
                    _currentIndex = 0;
                    ResetChildren();
                    return BTStatus.Failure;
                }
            }

            _currentIndex = 0;
            ResetChildren();
            return BTStatus.Success;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _currentIndex = 0;
            ResetChildren();
        }
    }

    /// <summary>
    /// 取反器（Inverter）：执行子节点并把 Success ↔ Failure 互换；Running 原样返回。
    /// 没有子节点时返回 Failure。
    /// </summary>
    public sealed class BTInverter : BTNode
    {
        /// <summary>创建无子节点的取反器。</summary>
        public BTInverter() { }

        /// <summary>创建取反器。</summary>
        /// <param name="child">子节点（可空）。</param>
        public BTInverter(BTNode? child) { Child = child; }

        /// <summary>创建带名称的取反器。</summary>
        /// <param name="name">节点名。</param>
        /// <param name="child">子节点（可空）。</param>
        public BTInverter(string name, BTNode? child)
        {
            Name = name ?? string.Empty;
            Child = child;
        }

        /// <summary>被取反的子节点。</summary>
        public BTNode? Child { get; set; }

        /// <summary><see cref="Child"/> 的别名（便于按「Node」命名的调用方使用）。</summary>
        public BTNode? Node
        {
            get => Child;
            set => Child = value;
        }

        /// <inheritdoc/>
        public override BTStatus Tick(BTContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            BTNode? child = Child;
            if (child == null) return BTStatus.Failure;
            BTStatus status = child.Tick(context);
            if (status == BTStatus.Success) return BTStatus.Failure;
            if (status == BTStatus.Failure) return BTStatus.Success;
            return BTStatus.Running;
        }

        /// <inheritdoc/>
        public override void Reset() => Child?.Reset();
    }

    /// <summary>
    /// 重复器（Repeat）：反复执行子节点。
    /// <para>
    /// <see cref="Count"/> = 0（或负数）表示无限循环：子节点每次 Success 后重置子节点并返回 Running，永不返回 Success；
    /// <see cref="Count"/> &gt; 0 时：子节点 Success 后重置子节点并计一次，达到次数返回 Success 并清零计数；
    /// 子节点 Running 原样返回 Running（不计数、不重置）；子节点 Failure 返回 Failure 并清零计数。
    /// 没有子节点时返回 Failure。
    /// </para>
    /// </summary>
    public sealed class BTRepeat : BTNode
    {
        private int _completed;

        /// <summary>创建无限重复器（Count=0，无子节点）。</summary>
        public BTRepeat() { }

        /// <summary>创建重复器并指定次数。</summary>
        /// <param name="count">重复次数；0=无限。</param>
        public BTRepeat(int count) { Count = count; }

        /// <summary>创建无限重复器并指定子节点。</summary>
        /// <param name="child">子节点（可空）。</param>
        public BTRepeat(BTNode? child) { Child = child; }

        /// <summary>创建重复器。</summary>
        /// <param name="child">子节点（可空）。</param>
        /// <param name="count">重复次数；0=无限。</param>
        public BTRepeat(BTNode? child, int count)
        {
            Child = child;
            Count = count;
        }

        /// <summary>创建重复器。</summary>
        /// <param name="count">重复次数；0=无限。</param>
        /// <param name="child">子节点（可空）。</param>
        public BTRepeat(int count, BTNode? child)
        {
            Count = count;
            Child = child;
        }

        /// <summary>创建带名称的重复器。</summary>
        /// <param name="name">节点名。</param>
        /// <param name="child">子节点（可空）。</param>
        /// <param name="count">重复次数；0=无限。</param>
        public BTRepeat(string name, BTNode? child, int count)
        {
            Name = name ?? string.Empty;
            Child = child;
            Count = count;
        }

        /// <summary>重复次数：&gt;0 为有限次数；0（或负数）为无限循环。默认 0（无限）。</summary>
        public int Count { get; set; }

        /// <summary>被重复执行的子节点。</summary>
        public BTNode? Child { get; set; }

        /// <summary><see cref="Child"/> 的别名（便于按「Node」命名的调用方使用）。</summary>
        public BTNode? Node
        {
            get => Child;
            set => Child = value;
        }

        /// <inheritdoc/>
        public override BTStatus Tick(BTContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            BTNode? child = Child;
            if (child == null) { _completed = 0; return BTStatus.Failure; }

            BTStatus status = child.Tick(context);
            if (status == BTStatus.Running) return BTStatus.Running;
            if (status == BTStatus.Failure)
            {
                _completed = 0;
                return BTStatus.Failure;
            }

            // 子节点成功：按契约重置子节点，使其可再次执行。
            child.Reset();
            int count = Count;
            if (count <= 0)
            {
                _completed = 0; // 无限循环：不累计次数
                return BTStatus.Running;
            }
            _completed++;
            if (_completed >= count)
            {
                _completed = 0;
                return BTStatus.Success;
            }
            return BTStatus.Running;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _completed = 0;
            Child?.Reset();
        }
    }

    /// <summary>
    /// 等待节点：跨帧累计 <see cref="BTContext.DeltaTime"/>，累计时长达到 <see cref="Seconds"/> 时返回 Success 并清零计时；
    /// 否则返回 Running。<see cref="Seconds"/> &lt;= 0（或 NaN）时立即返回 Success。
    /// <para>成功时自动清零，下一次进入重新计时；<see cref="Reset"/> 也会清零。</para>
    /// </summary>
    public sealed class BTWait : BTNode
    {
        private const double TimeEpsilon = 1e-5;
        private double _elapsed;

        /// <summary>创建等待 0 秒的节点（首次 Tick 立即成功）。</summary>
        public BTWait() { }

        /// <summary>创建等待节点。</summary>
        /// <param name="seconds">等待时长（秒）；&lt;=0 表示立即完成。</param>
        public BTWait(float seconds) { Seconds = seconds; }

        /// <summary>创建带名称的等待节点。</summary>
        /// <param name="seconds">等待时长（秒）；&lt;=0 表示立即完成。</param>
        /// <param name="name">节点名。</param>
        public BTWait(float seconds, string name)
        {
            Seconds = seconds;
            Name = name ?? string.Empty;
        }

        /// <summary>创建带名称的等待节点（名称在前）。</summary>
        /// <param name="name">节点名。</param>
        /// <param name="seconds">等待时长（秒）；&lt;=0 表示立即完成。</param>
        public BTWait(string name, float seconds)
        {
            Name = name ?? string.Empty;
            Seconds = seconds;
        }

        /// <summary>等待时长（秒）；&lt;=0 表示立即完成。默认 0。</summary>
        public float Seconds { get; set; }

        /// <inheritdoc/>
        public override BTStatus Tick(BTContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            float seconds = Seconds;
            if (float.IsNaN(seconds) || seconds <= 0f)
            {
                _elapsed = 0d;
                return BTStatus.Success;
            }

            float deltaTime = context.DeltaTime;
            if (deltaTime > 0f && float.IsFinite(deltaTime)) _elapsed += deltaTime;
            // 小容差：避免 0.1f 累加 10 次略小于 1.0 导致晚一帧完成。
            if (_elapsed + TimeEpsilon >= seconds)
            {
                _elapsed = 0d;
                return BTStatus.Success;
            }
            return BTStatus.Running;
        }

        /// <inheritdoc/>
        public override void Reset() => _elapsed = 0d;
    }

    /// <summary>
    /// 条件节点：调用 <see cref="Predicate"/> 判定黑板；真 → Success，假 → Failure（从不返回 Running）。
    /// </summary>
    public sealed class BTCondition : BTNode
    {
        /// <summary>创建空条件节点（Predicate 为 null，Tick 返回 Failure）；随后可给 <see cref="Predicate"/> 赋值。</summary>
        public BTCondition() { }

        /// <summary>创建条件节点。</summary>
        /// <param name="predicate">判定函数（参数为当前黑板，不可为 null）。</param>
        public BTCondition(Func<Blackboard, bool> predicate)
            => Predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));

        /// <summary>创建带名称的条件节点。</summary>
        /// <param name="name">节点名。</param>
        /// <param name="predicate">判定函数（不可为 null）。</param>
        public BTCondition(string name, Func<Blackboard, bool> predicate)
            : this(predicate)
        {
            Name = name ?? string.Empty;
        }

        /// <summary>判定函数：参数为当前黑板，返回 true 表示条件成立。</summary>
        public Func<Blackboard, bool>? Predicate { get; set; }

        /// <inheritdoc/>
        public override BTStatus Tick(BTContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            Func<Blackboard, bool>? predicate = Predicate;
            if (predicate == null) return BTStatus.Failure;
            return predicate(context.Blackboard) ? BTStatus.Success : BTStatus.Failure;
        }
    }

    /// <summary>
    /// 动作节点：调用 <see cref="Action"/> 执行具体行为，返回值即节点结果（可返回 Running 以跨帧执行）。
    /// </summary>
    public sealed class BTAction : BTNode
    {
        /// <summary>创建空动作节点（Action 为 null，Tick 返回 Failure）；随后可给 <see cref="Action"/> 赋值。</summary>
        public BTAction() { }

        /// <summary>创建动作节点。</summary>
        /// <param name="action">动作函数（参数为执行上下文，不可为 null）。</param>
        public BTAction(Func<BTContext, BTStatus> action)
            => Action = action ?? throw new ArgumentNullException(nameof(action));

        /// <summary>创建带名称的动作节点。</summary>
        /// <param name="name">节点名。</param>
        /// <param name="action">动作函数（不可为 null）。</param>
        public BTAction(string name, Func<BTContext, BTStatus> action)
            : this(action)
        {
            Name = name ?? string.Empty;
        }

        /// <summary>动作函数：参数为执行上下文，返回节点结果。</summary>
        public Func<BTContext, BTStatus>? Action { get; set; }

        /// <inheritdoc/>
        public override BTStatus Tick(BTContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            Func<BTContext, BTStatus>? action = Action;
            return action == null ? BTStatus.Failure : action(context);
        }
    }

    /// <summary>
    /// 行为树（纯代码定义）：一个名称 + 根节点。每次 <see cref="Tick"/> 把上下文交给根节点执行；
    /// <see cref="Reset"/> 递归重置根节点及其子节点的跨帧状态。
    /// <para>无根节点时 Tick 返回 Failure。</para>
    /// </summary>
    public sealed class BehaviorTree
    {
        /// <summary>创建空行为树（Root=null，Name=""）。</summary>
        public BehaviorTree() { }

        /// <summary>创建带名称的空行为树（Root=null）。</summary>
        /// <param name="name">行为树名称。</param>
        public BehaviorTree(string name) { Name = name ?? string.Empty; }

        /// <summary>创建行为树。</summary>
        /// <param name="root">根节点。</param>
        public BehaviorTree(BTNode root) { Root = root; }

        /// <summary>创建带名称的行为树。</summary>
        /// <param name="name">行为树名称。</param>
        /// <param name="root">根节点。</param>
        public BehaviorTree(string name, BTNode root)
        {
            Name = name ?? string.Empty;
            Root = root;
        }

        /// <summary>行为树名称（便于调试/显示）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>根节点；null 时 <see cref="Tick"/> 返回 Failure。</summary>
        public BTNode? Root { get; set; }

        /// <summary>执行一次行为树。</summary>
        /// <param name="context">执行上下文（不可为 null）。</param>
        /// <returns>根节点结果；无根节点返回 Failure。</returns>
        public BTStatus Tick(BTContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            BTNode? root = Root;
            return root == null ? BTStatus.Failure : root.Tick(context);
        }

        /// <summary>重置整棵树的跨帧状态（根节点及其子节点的 Reset 链）。</summary>
        public void Reset() => Root?.Reset();
    }

    /// <summary>
    /// 行为树运行时实例：绑定一棵行为树与一块黑板，负责每帧构造/同步上下文并驱动 Tick。
    /// <para>
    /// <see cref="Tick"/> 把步长参数写入 <see cref="DeltaTime"/> 并同步到 <see cref="BTContext"/>，
    /// 再把 <see cref="Blackboard"/> 与 <see cref="UserData"/> 传入；<see cref="Reset"/> 递归重置树并清零 DeltaTime（不清黑板）。
    /// </para>
    /// </summary>
    public sealed class BehaviorTreeInstance
    {
        private BehaviorTree _tree;
        private Blackboard _blackboard;
        private readonly BTContext _context = new BTContext();

        /// <summary>创建空实例（Tree 为空行为树、Blackboard 为新黑板）；随后可用对象初始化器或属性赋值配置。</summary>
        public BehaviorTreeInstance()
        {
            _tree = new BehaviorTree();
            _blackboard = new Blackboard();
            _context.Blackboard = _blackboard;
        }

        /// <summary>创建行为树实例。</summary>
        /// <param name="tree">行为树（不可为 null）。</param>
        /// <param name="blackboard">使用的黑板；null 时新建一块（可通过 <see cref="Blackboard"/> 访问）。</param>
        public BehaviorTreeInstance(BehaviorTree tree, Blackboard? blackboard = null)
        {
            _tree = tree ?? throw new ArgumentNullException(nameof(tree));
            _blackboard = blackboard ?? new Blackboard();
            _context.Blackboard = _blackboard;
        }

        /// <summary>所驱动的行为树（赋 null 归一为空行为树）。</summary>
        public BehaviorTree Tree
        {
            get => _tree;
            set => _tree = value ?? new BehaviorTree();
        }

        /// <summary>实例使用的黑板（赋 null 归一为新黑板）。</summary>
        public Blackboard Blackboard
        {
            get => _blackboard;
            set
            {
                _blackboard = value ?? new Blackboard();
                _context.Blackboard = _blackboard;
            }
        }

        /// <summary>最近一次 <see cref="Tick"/> 使用的步长（秒）；也可在 Tick 前手动赋值（Tick 参数优先）。</summary>
        public float DeltaTime { get; set; }

        /// <summary>用户数据：每次 Tick 原样写入 <see cref="BTContext.UserData"/>。</summary>
        public object? UserData { get; set; }

        /// <summary>本实例复用的执行上下文（每次 Tick 自动同步黑板/步长/UserData）。</summary>
        public BTContext Context => _context;

        /// <summary>推进一次行为树。</summary>
        /// <param name="deltaTime">本帧步长（秒）。</param>
        /// <returns>根节点结果。</returns>
        public BTStatus Tick(float deltaTime)
        {
            DeltaTime = deltaTime;
            _context.Blackboard = _blackboard;
            _context.DeltaTime = deltaTime;
            _context.UserData = UserData;
            return _tree.Tick(_context);
        }

        /// <summary>重置行为树的跨帧状态（递归 Reset 根节点），并清零 <see cref="DeltaTime"/>；不清空黑板与 UserData。</summary>
        public void Reset()
        {
            DeltaTime = 0f;
            _context.DeltaTime = 0f;
            _tree.Reset();
        }
    }
}
