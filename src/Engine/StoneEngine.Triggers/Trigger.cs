using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;

namespace StoneEngine.Triggers
{
    /// <summary>可序列化的判定框形状种类（接口本身不能进场景资产）。</summary>
    public enum TriggerShapeKind
    {
        Rectangle,
        Circle,
        Polygon,
    }

    /// <summary>
    /// 触发器组件：挂到节点上，定义一个「判定框区域 + 触发规则」。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 接触判定有三种<b>可独立勾选</b>的方式（见 <see cref="DetectColliders"/> /
    /// <see cref="DetectTriggerBodies"/> / <see cref="DetectTriggerShapes"/>）：
    /// 触发器刚体 vs 普通碰撞体、触发器刚体 vs 触发器刚体、纯 Trigger 形状 vs Trigger 形状。
    /// 前两种需要本节点挂 <c>RigidBody2D</c>（用双方碰撞体相交）；第三种只看 Trigger 形状，
    /// 目标需勾 <see cref="TriggerTarget.UseTriggerShape"/>。
    /// </para>
    /// <para>
    /// <b>不再使用「目标原点进入判定框」的点判定</b>：目标必须属于上述三类之一
    /// （有碰撞体 / 有 Trigger 且目标勾了 UseTriggerShape）。
    /// </para>
    /// <para>
    /// 检测由 <see cref="TriggerSystem"/> 在固定步统一调度：
    /// <list type="bullet">
    /// <item>相位变化（Enter / Stay / Exit）通过 <see cref="OnEnter"/> / <see cref="OnStay"/> / <see cref="OnExit"/> 通知 C# 侧；</item>
    /// <item>脚本侧由桥接层订阅这些事件并转成脚本事件广播（热重载安全）。</item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <example>
    /// 创建一个检测玩家的矩形传送门触发器（方式 3：双方 Trigger 形状）：
    /// <code>
    /// var portal = new Trigger(new RectangleTriggerShape(Vector2.Zero, 120, 120))
    /// {
    ///     Layer = TriggerLayer.Zone,
    ///     TargetMask = TriggerLayer.Player,
    /// };
    /// portal.OnEnter += e =&gt; Console.WriteLine($"玩家进入传送门：{e.Other.Name}");
    /// node.Components.Add(portal);
    /// // 目标节点：Trigger + TriggerTarget { UseTriggerShape = true }
    /// </code>
    /// </example>
    public sealed class Trigger : IComponent
    {
        private Node? _mountNode;
        private readonly List<Node> _explicitTargets = new();

        private ITriggerShape _shape = new RectangleTriggerShape();
        private TriggerShapeKind _shapeKind = TriggerShapeKind.Rectangle;
        private Vector2 _shapeOffset;
        private Vector2 _shapeSize = new(RectangleTriggerShape.DefaultSize, RectangleTriggerShape.DefaultSize);
        private float _shapeRadius = RectangleTriggerShape.DefaultSize * 0.5f;
        private int _shapeSegments = 16;
        private bool _shapeFollowsNodeScale;
        private List<Vector2> _shapeVertices = new()
        {
            new Vector2(-32f, -32f),
            new Vector2(32f, -32f),
            new Vector2(0f, 32f),
        };

        /// <summary>
        /// 获取或设置判定框形状（矩形 / 圆 / 多边形）。
        /// </summary>
        /// <value>实现 <see cref="ITriggerShape"/> 的形状实例，不可为 <see langword="null"/>。</value>
        /// <remarks>接口实例本身不序列化；场景资产写入下面的 Shape* 镜像属性。</remarks>
        public ITriggerShape Shape
        {
            get => _shape;
            set
            {
                _shape = value ?? new RectangleTriggerShape();
                SyncShapeFieldsFromShape();
                ApplyShapeScaleMode();
            }
        }

        /// <summary>判定框形状种类。</summary>
        [SceneProperty(Category = "Trigger", Label = "判定形状", Order = 10)]
        public TriggerShapeKind ShapeKind
        {
            get => _shapeKind;
            set
            {
                if (_shapeKind == value) return;
                _shapeKind = value;
                RebuildShapeFromFields();
            }
        }

        /// <summary>判定框局部中心偏移（像素，相对节点原点）。</summary>
        [SceneProperty(Category = "Trigger", Label = "形状偏移", Order = 11)]
        public Vector2 ShapeOffset
        {
            get => _shapeOffset;
            set
            {
                if (_shapeOffset == value) return;
                _shapeOffset = value;
                RebuildShapeFromFields();
            }
        }

        /// <summary>矩形判定框全尺寸（像素）。</summary>
        [SceneProperty(Category = "Trigger", Label = "矩形尺寸", Order = 12,
            EnabledWhen = "ShapeKind == Rectangle")]
        public Vector2 ShapeSize
        {
            get => _shapeSize;
            set
            {
                var normalized = new Vector2(Math.Max(0.01f, Math.Abs(value.X)),
                    Math.Max(0.01f, Math.Abs(value.Y)));
                if (_shapeSize == normalized) return;
                _shapeSize = normalized;
                RebuildShapeFromFields();
            }
        }

        /// <summary>圆形判定框半径（像素）。</summary>
        [SceneProperty(Category = "Trigger", Label = "圆半径", Order = 13,
            Min = 0.01, Step = 1, EnabledWhen = "ShapeKind == Circle")]
        public float ShapeRadius
        {
            get => _shapeRadius;
            set
            {
                float normalized = Math.Max(0.01f, Math.Abs(value));
                if (Math.Abs(_shapeRadius - normalized) < 0.0001f) return;
                _shapeRadius = normalized;
                RebuildShapeFromFields();
            }
        }

        /// <summary>圆形近似多边形边数（3–128）。</summary>
        [SceneProperty(Category = "Trigger", Label = "圆边数", Order = 14, Min = 3, Max = 128, Step = 1,
            EnabledWhen = "ShapeKind == Circle")]
        public int ShapeSegments
        {
            get => _shapeSegments;
            set
            {
                int clamped = Math.Clamp(value, 3, 128);
                if (_shapeSegments == clamped) return;
                _shapeSegments = clamped;
                RebuildShapeFromFields();
            }
        }

        /// <summary>
        /// 判定框是否跟随节点缩放。默认 false：80×80 的判定框就是 80×80 世界像素，
        /// 避免 Node 缩放 5 时体积膨胀成 400×400 造成“没接触也触发”。
        /// </summary>
        [SceneProperty(Category = "Trigger", Label = "跟随节点缩放", Order = 16)]
        public bool ShapeFollowsNodeScale
        {
            get => _shapeFollowsNodeScale;
            set
            {
                if (_shapeFollowsNodeScale == value) return;
                _shapeFollowsNodeScale = value;
                ApplyShapeScaleMode();
            }
        }

        /// <summary>多边形本地顶点（相对节点原点，至少 3 个；可增删）。</summary>
        [SceneProperty(Category = "Trigger", Label = "多边形顶点", Order = 15,
            EnabledWhen = "ShapeKind == Polygon")]
        public List<Vector2> ShapeVertices
        {
            get => _shapeVertices;
            set
            {
                _shapeVertices = value ?? new List<Vector2>();
                RebuildShapeFromFields();
            }
        }

        /// <summary>
        /// 获取或设置本触发器自身的语义层。
        /// </summary>
        /// <value>
        /// 层标识，仅作自身语义标识，**不参与匹配**；真正用于过滤目标的是 <see cref="TargetMask"/>。
        /// 默认 <see cref="TriggerLayer.Default"/>。
        /// </value>
        /// <remarks>
        /// 例如 Zone 触发器不应只接受 Zone 层目标——自身的 <see cref="Layer"/> 只为便于调试与归类。
        /// </remarks>
        [SceneProperty(Category = "Trigger", Label = "触发器层", Order = 20)]
        public TriggerLayer Layer { get; set; } = TriggerLayer.Default;

        /// <summary>
        /// 获取或设置本触发器「接受的目标层掩码」。
        /// </summary>
        /// <value>
        /// 目标的 <see cref="TriggerTarget.Layer"/> 与掩码按位相交即匹配。
        /// 默认 <see cref="TriggerLayer.All"/>（接受所有层目标）。
        /// </value>
        /// <remarks>
        /// 例：传送门触发器设 <c>TargetMask = TriggerLayer.Player</c>，则只检测 Player 层目标。
        /// </remarks>
        [SceneProperty(Category = "Trigger", Label = "目标层掩码", Order = 21)]
        public TriggerLayer TargetMask { get; set; } = TriggerLayer.All;

        /// <summary>
        /// 获取或设置目标过滤委托。
        /// </summary>
        /// <value>
        /// 返回 <see langword="true"/> 表示「该节点可作为检测目标」。为 <see langword="null"/> 时，
        /// 默认只检测挂了 <see cref="TriggerTarget"/> 且层匹配 <see cref="TargetMask"/> 的节点。
        /// </value>
        /// <remarks>
        /// 可自定义（例如按节点名称前缀、按是否存在某自定义组件），优先级高于默认规则。
        /// </remarks>
        public Predicate<Node>? TargetFilter { get; set; }

        /// <summary>
        /// 获取显式目标绑定白名单（只读视图）。
        /// </summary>
        /// <value>通过 <see cref="AddTarget"/> / <see cref="RemoveTarget"/> 维护的节点列表。</value>
        /// <remarks>
        /// <para>
        /// <b>非空时优先于 <see cref="TargetMask"/> 与 <see cref="TargetFilter"/>：</b>只检测列表内的节点，
        /// 完全忽略层掩码（仍会排除自身）。适合「这个开关只认这一个拉杆」这类精确绑定。
        /// </para>
        /// <para>
        /// 与 <see cref="TargetFilter"/>（委托，属代码资产、无法存档）不同，本列表通过节点
        /// <see cref="Node.Guid"/> 参与存档往返，是「可持久化的目标绑定」。
        /// </para>
        /// </remarks>
        public IReadOnlyList<Node> ExplicitTargets => _explicitTargets;

        /// <summary>添加一个显式目标绑定（已存在则不重复添加）。</summary>
        /// <param name="target">目标节点。</param>
        /// <exception cref="ArgumentNullException">当 <paramref name="target"/> 为 <see langword="null"/> 时抛出。</exception>
        public void AddTarget(Node target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (!_explicitTargets.Contains(target)) _explicitTargets.Add(target);
        }

        /// <summary>移除一个显式目标绑定。</summary>
        /// <param name="target">目标节点。</param>
        /// <returns>是否确实移除了。</returns>
        public bool RemoveTarget(Node target) => target != null && _explicitTargets.Remove(target);

        /// <summary>清空全部显式目标绑定（清空后回到「按层掩码 + 过滤器」的默认匹配）。</summary>
        public void ClearTargets() => _explicitTargets.Clear();

        /// <summary>
        /// 获取或设置是否只触发一次。
        /// </summary>
        /// <value>
        /// <see langword="true"/> 表示 Enter 后整体禁用，不再产生任何事件；默认 <see langword="false"/>。
        /// </value>
        [SceneProperty(Category = "Trigger", Label = "只触发一次", Order = 22)]
        public bool OneShot { get; set; }

        // ==================== 三种接触方式（M2 语义定稿，可独立勾选）====================

        /// <summary>
        /// <b>方式 1</b>：本节点（Trigger + RigidBody2D）的碰撞体，与「普通碰撞体」目标
        /// （有 RigidBody2D、<b>没有</b> Trigger）的碰撞体相交时触发。
        /// <para>默认 <see langword="false"/>：避免旧场景突然开始检测墙体/瓦片碰撞体。</para>
        /// <para>需要本节点挂 <see cref="StoneEngine.Components.IColliderShape2D"/>（RigidBody2D 实现）；
        /// 没有碰撞体时本方式自动跳过。</para>
        /// </summary>
        [SceneProperty(Category = "Trigger", Label = "检测普通碰撞体", Order = 40)]
        public bool DetectColliders { get; set; }

        /// <summary>
        /// <b>方式 2</b>：本节点（Trigger + RigidBody2D）的碰撞体，与另一个「触发器刚体」
        /// （Trigger + RigidBody2D）的碰撞体相交时触发。
        /// <para>默认 <see langword="false"/>；同样要求双方都有 RigidBody2D 碰撞体。</para>
        /// </summary>
        [SceneProperty(Category = "Trigger", Label = "检测触发器刚体", Order = 41)]
        public bool DetectTriggerBodies { get; set; }

        /// <summary>
        /// <b>方式 3</b>：本 Trigger 的判定形状，与目标 Trigger 的判定形状相交时触发
        /// （<b>只按触发器形状</b>，不看刚体碰撞体）。
        /// <para>默认 <see langword="true"/>：保留既有「体积级感应」能力；但仍需目标
        /// <see cref="TriggerTarget.UseTriggerShape"/> 勾选（默认关闭），因此不会改变旧场景行为。</para>
        /// </summary>
        [SceneProperty(Category = "Trigger", Label = "检测触发器形状", Order = 42)]
        public bool DetectTriggerShapes { get; set; } = true;

        /// <summary>
        /// 只读诊断：本节点是否具备可用于方式 1/2 的 RigidBody 碰撞体。
        /// <para>为 false 时，即使勾选「检测普通碰撞体 / 检测触发器刚体」也不会生效
        /// （几何来自 RigidBody2D 碰撞体，不是 Trigger 形状）。</para>
        /// </summary>
        [SceneProperty(Category = "Trigger", Label = "本节点碰撞体（只读）", Order = 43)]
        public bool HasColliderGeometry
            => _mountNode?.GetComponent<IColliderShape2D>() is { HasColliderShape: true };

        /// <summary>目标进入时调用的脚本/组件 [EventCallback] 方法名；空 = 不派发。</summary>
        [SceneProperty(Category = "Trigger", Label = "Enter 回调", Order = 30,
            AssetType = ScenePropertyAssetType.EventCallback)]
        public string? EnterCallback { get; set; }

        /// <summary>目标停留时调用的 [EventCallback] 方法名；空 = 不派发。</summary>
        [SceneProperty(Category = "Trigger", Label = "Stay 回调", Order = 31,
            AssetType = ScenePropertyAssetType.EventCallback)]
        public string? StayCallback { get; set; }

        /// <summary>目标离开时调用的 [EventCallback] 方法名；空 = 不派发。</summary>
        [SceneProperty(Category = "Trigger", Label = "Exit 回调", Order = 32,
            AssetType = ScenePropertyAssetType.EventCallback)]
        public string? ExitCallback { get; set; }

        /// <summary>
        /// 获取是否已因 <see cref="OneShot"/> 而禁用。
        /// </summary>
        /// <value><see langword="true"/> 表示已触发过且被禁用；否则 <see langword="false"/>。</value>
        /// <remarks>由 <see cref="RaiseEnter"/> 在 OneShot 模式下置位，外部只读。</remarks>
        public bool Consumed { get; private set; }

        /// <summary>
        /// 目标进入区域时触发（新进入）。
        /// </summary>
        /// <remarks>事件参数为承载本次触发信息的 <see cref="TriggerEventArgs"/>。</remarks>
        public event Action<TriggerEventArgs>? OnEnter;

        /// <summary>
        /// 目标停留在区域内时每帧触发。
        /// </summary>
        /// <remarks>事件参数为承载本次触发信息的 <see cref="TriggerEventArgs"/>。</remarks>
        public event Action<TriggerEventArgs>? OnStay;

        /// <summary>
        /// 目标离开区域时触发。
        /// </summary>
        /// <remarks>事件参数为承载本次触发信息的 <see cref="TriggerEventArgs"/>。</remarks>
        public event Action<TriggerEventArgs>? OnExit;

        /// <summary>从 Shape 实例回填可序列化镜像字段（外部直接换 Shape 时调用）。</summary>
        private void SyncShapeFieldsFromShape()
        {
            switch (_shape)
            {
                case RectangleTriggerShape rect:
                    _shapeKind = TriggerShapeKind.Rectangle;
                    _shapeOffset = rect.LocalOffset;
                    _shapeSize = new Vector2(rect.HalfWidth * 2f, rect.HalfHeight * 2f);
                    break;
                case CircleTriggerShape circle:
                    _shapeKind = TriggerShapeKind.Circle;
                    _shapeOffset = circle.LocalOffset;
                    _shapeRadius = circle.Radius;
                    _shapeSegments = Math.Clamp(circle.Segments, 3, 128);
                    break;
                case PolygonTriggerShape polygon:
                    _shapeKind = TriggerShapeKind.Polygon;
                    _shapeOffset = polygon.LocalOffset;
                    _shapeVertices = new List<Vector2>(polygon.LocalVertices);
                    break;
            }
        }

        /// <summary>按可序列化镜像字段重建 Shape（Inspector/场景反序列化逐字段写入时调用）。</summary>
        private void RebuildShapeFromFields()
        {
            switch (_shapeKind)
            {
                case TriggerShapeKind.Circle:
                    _shape = new CircleTriggerShape(_shapeOffset, Math.Max(0.01f, _shapeRadius))
                    {
                        Segments = Math.Clamp(_shapeSegments, 3, 128),
                    };
                    break;
                case TriggerShapeKind.Polygon:
                {
                    var verts = _shapeVertices ?? new List<Vector2>();
                    if (verts.Count < 3)
                    {
                        _shape = new PolygonTriggerShape(new[]
                        {
                            new Vector2(-32f, -32f),
                            new Vector2(32f, -32f),
                            new Vector2(0f, 32f),
                        }, _shapeOffset);
                    }
                    else
                    {
                        _shape = new PolygonTriggerShape(verts.ToArray(), _shapeOffset);
                    }
                    break;
                }
                default:
                    _shape = new RectangleTriggerShape(_shapeOffset,
                        Math.Max(0.01f, Math.Abs(_shapeSize.X)),
                        Math.Max(0.01f, Math.Abs(_shapeSize.Y)));
                    break;
            }
            ApplyShapeScaleMode();
        }

        private void ApplyShapeScaleMode()
        {
            switch (_shape)
            {
                case RectangleTriggerShape rect: rect.ScaleWithOwner = _shapeFollowsNodeScale; break;
                case CircleTriggerShape circle: circle.ScaleWithOwner = _shapeFollowsNodeScale; break;
                case PolygonTriggerShape polygon: polygon.ScaleWithOwner = _shapeFollowsNodeScale; break;
            }
        }

        /// <summary>
        /// 用<b>默认矩形判定框</b>构造触发器（<see cref="RectangleTriggerShape.DefaultSize"/> 见形）。
        /// </summary>
        /// <remarks>
        /// ★ 引擎约定：组件应有 public 无参构造，以适配 <c>AddComponent&lt;T&gt;</c>。
        /// 这里是编译期与编辑器都依赖的入口 ——
        /// <list type="bullet">
        /// <item><c>Node.AddComponent&lt;Trigger&gt;()</c>（泛型约束 <c>new()</c>）</item>
        /// <item>编辑器「添加组件」菜单 / 场景资产（<c>.scene.json</c>）按类型键反射创建组件</item>
        /// </list>
        /// 缺了它会<b>静默</b>无法创建（编辑器里表现为"添加组件菜单找不到 Trigger"）。
        /// 需要指定形状时用 <see cref="Trigger(ITriggerShape)"/>，或构造后改写 <see cref="Shape"/>。
        /// </remarks>
        public Trigger() => Shape = new RectangleTriggerShape();

        /// <summary>
        /// 用指定形状构造触发器。
        /// </summary>
        /// <param name="shape">判定框形状（矩形 / 圆 / 多边形），不可为 <see langword="null"/>。</param>
        /// <exception cref="ArgumentNullException">当 <paramref name="shape"/> 为 <see langword="null"/> 时抛出。</exception>
        public Trigger(ITriggerShape shape)
        {
            Shape = shape ?? throw new ArgumentNullException(nameof(shape));
        }

        /// <inheritdoc />
        public Node MountNode => _mountNode!;

        /// <inheritdoc />
        public void Mount(Node node) => _mountNode = node;

        /// <summary>
        /// 判断给定节点是否「可被本触发器检测」（层匹配 + 自定义过滤）。
        /// </summary>
        /// <param name="candidate">待判定的候选节点。</param>
        /// <returns>
        /// 若节点可通过层掩码校验（或自定义过滤）则返回 <see langword="true"/>，否则 <see langword="false"/>。
        /// 节点自身或与之相同的挂载节点永远返回 <see langword="false"/>（阻止自检测）。
        /// </returns>
        /// <remarks>
        /// 由 <see cref="TriggerSystem"/> 调用；外部一般无需直接调用。
        /// <para>
        /// ★ 这是「过滤器」层面的兼容入口：默认仍要求候选挂 <see cref="TriggerTarget"/>。
        /// 三种接触方式的实际判定走 <see cref="TriggerContactResolver.TryResolve"/> ——
        /// 其中「普通碰撞体」目标可以没有 <see cref="TriggerTarget"/>（方式 1 的常见用法）。
        /// </para>
        /// </remarks>
        public bool Accepts(Node candidate)
        {
            if (!MatchesFilter(candidate)) return false;
            // 显式绑定 / 自定义过滤器已经明确表态，不再要求 TriggerTarget。
            if (_explicitTargets.Count > 0 || TargetFilter != null) return true;
            // 默认：必须挂 TriggerTarget（且层匹配已在 MatchesFilter 中校验）
            return candidate.GetComponent<TriggerTarget>() != null;
        }

        /// <summary>
        /// 只做「目标过滤」：自身排除、显式白名单、<see cref="TriggerTarget.Layer"/> 与
        /// <see cref="TargetMask"/> 相交、自定义 <see cref="TargetFilter"/>。
        /// <para>与 <see cref="Accepts"/> 的差别：没有 <see cref="TriggerTarget"/> 的普通碰撞体
        /// 也可通过（方式 1 需要检测它们）。</para>
        /// </summary>
        /// <param name="candidate">候选节点。</param>
        /// <returns>是否允许作为本触发器的目标候选。</returns>
        internal bool MatchesFilter(Node candidate)
        {
            if (candidate == null || candidate == _mountNode) return false;

            // 显式绑定优先：白名单非空时只认这些目标，忽略层掩码与自定义过滤器。
            if (_explicitTargets.Count > 0) return _explicitTargets.Contains(candidate);

            // 层匹配：目标 TriggerTarget.Layer 与本触发器的 TargetMask 按位相交；
            // 注意触发器自身的 Layer 仅作标识，不参与匹配（Zone 触发器不应只接受 Zone 目标）。
            var target = candidate.GetComponent<TriggerTarget>();
            if (target != null && (target.Layer & TargetMask) == 0) return false;
            if (TargetFilter != null) return TargetFilter(candidate);
            return true;
        }

        // ===== 由 TriggerSystem 在相位变化时调用（internal：仅供 TriggerSystem 驱动） =====

        /// <summary>
        /// 触发「进入」事件；在 <see cref="OneShot"/> 模式下首次触发后置 <see cref="Consumed"/>。
        /// </summary>
        /// <param name="other">目标节点。</param>
        /// <param name="e">事件数据。</param>
        internal void RaiseEnter(Node other, TriggerEventArgs e)
        {
            if (Consumed) return;
            OnEnter?.Invoke(e);
            if (OneShot) { Consumed = true; }
        }

        /// <summary>
        /// 触发「停留」事件（每帧，当目标持续在区域内）。
        /// </summary>
        /// <param name="other">目标节点。</param>
        /// <param name="e">事件数据。</param>
        internal void RaiseStay(Node other, TriggerEventArgs e)
        {
            if (Consumed) return;
            OnStay?.Invoke(e);
        }

        /// <summary>
        /// 触发「离开」事件。
        /// </summary>
        /// <param name="other">目标节点。</param>
        /// <param name="e">事件数据。</param>
        internal void RaiseExit(Node other, TriggerEventArgs e)
        {
            if (Consumed) return;
            OnExit?.Invoke(e);
        }
    }
}
