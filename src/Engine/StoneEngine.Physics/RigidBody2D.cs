using Microsoft.Xna.Framework;
using nkast.Aether.Physics2D.Dynamics;
using nkast.Aether.Physics2D.Dynamics.Contacts;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Core.Pooling;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;
using AetherVector2 = nkast.Aether.Physics2D.Common.Vector2;

namespace StoneEngine.Physics
{
    /// <summary>
    /// 编辑器可编辑的碰撞形状类型（<b>镜像描述</b>：编辑器改这些属性，由
    /// <see cref="RigidBody2D.SyncColliderFromMirror"/> 同步到唯一 Fixture）。
    /// </summary>
    public enum ColliderShapeType
    {
        /// <summary>无形状（不创建夹具）。</summary>
        None = 0,
        /// <summary>矩形（由 <c>BoxSize</c>/<c>BoxOffset</c> 描述）。</summary>
        Box = 1,
        /// <summary>圆形（由 <c>CircleRadius</c>/<c>CircleOffset</c> 描述）。</summary>
        Circle = 2,
        /// <summary>多边形（由 <c>PolygonVertices</c>/<c>PolygonOffset</c> 描述；顶点须凸、不可自交）。</summary>
        Polygon = 3,
        /// <summary>
        /// <b>闭环链</b>（由 <c>LoopVertices</c>/<c>LoopOffset</c> 描述；顶点<b>可凹</b>、自动闭合、不可自交，
        /// 无质量 ⇒ 只适合静态体）。
        /// <para>
        /// 与 <see cref="Polygon"/> 的关键差异：<c>Body.CreatePolygon</c> 会对凹顶点表<b>静默凸包化</b>
        /// （凹腔被填死），而 <c>Body.CreateLoopShape</c> 逐段精确表达凹形（实测 195 顶点不截断）。
        /// 瓦片图层「按连通区域合并成大多边形」正是凹形的典型场景，故单独成类。
        /// </para>
        /// </summary>
        Loop = 4,
    }

    // ==================== 碰撞层过滤（基于 Aether 的 Categories + CollidesWith 位掩码）====================

    /// <summary>
    /// 预设碰撞层标签（位标志，可组合）。用于与 <see cref="CollisionCategories"/> / <see cref="CollidesWith"/> 配合。
    /// 0x0001 ~ 0x8000 共 16 层可自由定义；Category1=默认层，Ground=建议的地面层，Player=建议的玩家层，Pickup=建议的拾取层。
    /// 预留 All = 0xFFFF 表示匹配所有层，None = 0 表示不与任何层碰撞。
    /// </summary>
    [Flags]
    public enum CollisionCategory : ushort
    {
        None = 0x0000,
        Category1 = 0x0001, Category2 = 0x0002, Category3 = 0x0004, Category4 = 0x0008,
        Category5 = 0x0010, Category6 = 0x0020, Category7 = 0x0040, Category8 = 0x0080,
        Category9 = 0x0100, Category10 = 0x0200, Category11 = 0x0400, Category12 = 0x0800,
        Category13 = 0x1000, Category14 = 0x2000, Category15 = 0x4000, Category16 = 0x8000,

        /// <summary>建议的默认层（与 Category1 等价）。</summary>
        Default = Category1,
        /// <summary>建议的地面/地形层。</summary>
        Ground = Category2,
        /// <summary>建议的玩家层。</summary>
        Player = Category3,
        /// <summary>建议的敌人/NPC 层。</summary>
        Enemy = Category4,
        /// <summary>建议的可拾取物品层。</summary>
        Pickup = Category5,
        /// <summary>建议的传感器/触发器专用层（不参与物理阻挡，仅用于事件）。</summary>
        Trigger = Category6,

        All = 0xFFFF
    }

    /// <summary>
    /// 2D 刚体组件：挂在 Node 上，即可被 Scene 关联的物理世界收集参与模拟。
    /// 封装原则（内部 1 Body + 1 Fixture，单一形状）：
    ///   - 不再继承 Aether.Body，改为内部持有一个 internal Body _body，外部无法直接拿到 Body/Fixture，
    ///     因此无法在外部 FixtureList.Add/Remove 破坏"一刚体一夹具"的约束。
    ///   - PhysicsController（同程序集）通过 internal Body Body 属性访问内部 Body。
    ///   - 单向数据流：
    ///     Dynamic：物理积分结果 → 写回 MountNode.Transform；用户改 Transform 等价 teleport（下次 Step 前同步回 Body）。
    ///     Static/Kinematic：MountNode.Transform 即真相源，每帧 Step 前同步到 Body。
    /// </summary>
    public sealed class RigidBody2D : IComponent, IInitializable, IInitializableDriver, IDisposable, IPoolable, IColliderShape2D
    {
        // ==================== 内部封装的物理对象（internal 让 PhysicsController 可访问，外部不可见）====================

        /// <summary>内部 Aether 物理 Body。internal 仅供同程序集的 PhysicsController 访问。</summary>
        internal Body Body { get; private set; }

        /// <summary>唯一关联的 Fixture。一个 RigidBody2D 固定只有一个形状/夹具。</summary>
        internal Fixture Fixture { get; private set; }

        // ==================== 组件字段 ====================

        private Node _mountNode;

        private bool _isPhysicsInitialized;

        private ScenePhysicsBinding _binding;

        private readonly Queue<Action> _pendingOps = new();

        private BodyType? _pendingBodyType;

        /// <summary>
        /// 本地记录的碰撞层所属（即使 Fixture 尚未创建也能记录，等 WithBox/WithCircle 创建 Fixture 后自动同步）。
        /// 解决：SetCollisionLayers 在 WithBox 之前调用（或预热实例尚未进 World）导致层值丢失的问题。
        /// </summary>
        private CollisionCategory _cachedCategories = CollisionCategory.Default;
        /// <summary>本地记录的可碰撞掩码（用于 Fixture 创建后自动回填）。</summary>
        private CollisionCategory _cachedCollidesWith = CollisionCategory.All;
        /// <summary>标记缓存值是否被显式设置（区分 Default/All 是否是用户真的显式写的）。</summary>
        private bool _categoriesExplicitlySet;
        private bool _collidesWithExplicitlySet;

        /// <summary>创建 Fixture 后，把本地缓存的碰撞层值同步到 Fixture 上。</summary>
        private void SyncCachedCollisionLayersToFixture()
        {
            if (Fixture == null) return;
            if (_categoriesExplicitlySet) Fixture.CollisionCategories = (Category)_cachedCategories;
            if (_collidesWithExplicitlySet) Fixture.CollidesWith = (Category)_cachedCollidesWith;
        }

        /// <summary>组件类名（调试用）。</summary>
        public string ClassName => GetType().Name;

        /// <summary>组件显示名（调试用）。</summary>
        public string Name { get; set; }

        /// <summary>任意附加标签（调试/业务用）。</summary>
        public object Tag { get; set; }

        private bool _enabled;

        /// <summary>
        /// 是否启用（启用时自动注册到场景物理世界并参与模拟；关闭时自动解绑）。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "启用")]
        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                if (_enabled) OnEnable();
                else OnDisable();
                EnabledChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>更新顺序（本组件由物理控制器驱动，通常无需修改）。</summary>
        public int UpdateOrder { get; set; } = 0;

        // ==================== 对外暴露的物理属性（像素单位）====================

        /// <summary>刚体类型（Dynamic/Static/Kinematic）。</summary>
        [SceneProperty(Category = "Physics", Label = "刚体类型", EnabledWhen = "Body != null")]
        public BodyType BodyType
        {
            get => Body?.BodyType ?? _pendingBodyType ?? BodyType.Dynamic;
            set
            {
                if (Body != null && _isPhysicsInitialized)
                    Body.BodyType = value;
                else
                    _pendingBodyType = value;
            }
        }

        /// <summary>刚体形状相对挂载节点的偏移（像素）。默认 Zero。</summary>
        [SceneProperty(Category = "Physics", Label = "位置偏移量")]
        public Vector2 Offset { get; set; } = Vector2.Zero;

        // ==================== 编辑器可编辑的碰撞形状镜像（[SceneProperty] 元数据驱动）====================
        // AddCollider 会同步回填；编辑器可视化 Provider 读这些属性绘制并拖拽编辑；
        // ★ 引擎侧由 SyncColliderFromMirror() 把镜像属性落到唯一 Fixture（编辑器只管数据驱动）。
        // ★★ 镜像属性【按形状互斥】：安装夹具 / 同步镜像时一律经 EnsureShapeMirrorsExclusive() 清空
        //   其它形状的参数 —— 这些镜像是**带默认值**的普通属性（BoxSize 默认 16×16、CircleRadius 默认 8），
        //   只写"自己这一份"会把默认值残留在别的形状上 ⇒ 按数据分支的消费者（编辑器碰撞轮廓的盒分支、
        //   碰撞 Gizmo 命中测试）把它当真，在非盒形状上多画一个"幻影盒"（2026-10-16 根因取证：
        //   Union 大的多边形内部出现"分缝线"，就是环体上残留 BoxSize=16×16 的盒边）。

        /// <summary>碰撞形状类型（None=无形状；Box/Circle/Polygon 对应各自的镜像属性）。</summary>
        [SceneProperty(Category = "Physics", Label = "碰撞形状")]
        public ColliderShapeType ColliderShape { get; set; }

        /// <summary>
        /// 矩形碰撞体尺寸（像素；ColliderShape=Box 时启用）。
        /// <para>★ 默认 100×100（首次切到 Box 时使用；2026-12-22 从 16 调整为基础值 100），但<b>仅当形状真的是 Box</b> 时才有意义 —— 装非盒形状时由
        /// <c>EnsureShapeMirrorsExclusive</c> 归零，避免消费者把默认值当真（"幻影盒"，见该类顶部说明）。</para>
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "矩形碰撞体尺寸", EnabledWhen = "ColliderShape == Box")]
        public Vector2 BoxSize { get; set; } = new Vector2(100, 100);

        /// <summary>矩形碰撞体中心偏移（像素，相对节点原点）。</summary>
        [SceneProperty(Category = "Physics", Label = "矩形碰撞体中心偏移量", EnabledWhen = "ColliderShape == Box")]
        public Vector2 BoxOffset { get; set; } = Vector2.Zero;

        /// <summary>圆形碰撞体半径（像素；ColliderShape=Circle 时启用）。首次切到 Circle 默认基础值 100。</summary>
        [SceneProperty(Category = "Physics", Label = "圆形碰撞体半径", Min = 1, EnabledWhen = "ColliderShape == Circle")]
        public float CircleRadius { get; set; } = 100f;

        /// <summary>圆形碰撞体圆心偏移（像素，相对节点原点）。</summary>
        [SceneProperty(Category = "Physics", Label = "圆形碰撞体中心偏移量", EnabledWhen = "ColliderShape == Circle")]
        public Vector2 CircleOffset { get; set; } = Vector2.Zero;

        /// <summary>
        /// <b>多边形碰撞体顶点</b>（像素，<b>以图形原点为中心</b>；ColliderShape=Polygon 时启用）。
        /// <para>
        /// 声明为 <see cref="List{T}"/> 而非 <c>T[]</c>：属性序列化按<b>声明类型</b>进行
        /// （<c>SceneAssetSerializer.ValueToJson</c>），而检查器的序列编辑器提交的是 <c>List&lt;T&gt;</c>，
        /// 数组声明会产生"声明类型与提交类型不匹配"的提交失败。
        /// </para>
        /// <para>顶点须<b>凸、不可自交</b>（物理侧要求）；编辑器生成器会自动凸化。</para>
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "多边形碰撞体顶点", EnabledWhen = "ColliderShape == Polygon")]
        public List<Vector2> PolygonVertices { get; set; } = new List<Vector2>();

        /// <summary>多边形整体偏移（像素，相对节点原点）。</summary>
        [SceneProperty(Category = "Physics", Label = "多边形碰撞体整体偏移量", EnabledWhen = "ColliderShape == Polygon")]
        public Vector2 PolygonOffset { get; set; } = Vector2.Zero;

        /// <summary>
        /// <b>闭环链顶点</b>（像素，<b>以节点原点为参照</b>，按行进顺序排列、<b>不重复首点</b>；
        /// ColliderShape=Loop 时启用）。
        /// <para>
        /// 与 <see cref="PolygonVertices"/> 的差异：顶点<b>允许凹</b>（物理侧逐段精确表达）、段数不限；
        /// 但链<b>没有面积/质量</b> ⇒ 只适合 <c>Static</c>/<c>Kinematic</c> 体。
        /// 链为<b>两侧碰撞</b>（内/外侧都有效，任意绕向均可 —— 见 <see cref="LoopCollider2D"/> 备注）；
        /// 本引擎统一按"材料恒在 <c>cross(行进方向, 指向材料) &gt; 0</c> 侧"生成（几何自洽约定，非物理必需）。
        /// </para>
        /// <para>
        /// 声明为 <see cref="List{T}"/> 的理由同 <see cref="PolygonVertices"/>（属性序列化按声明类型进行）。
        /// 编辑器侧由「生成碰撞体」对话框 / 瓦片地图生成器写入，通常不需手改。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "闭环链顶点", EnabledWhen = "ColliderShape == Loop")]
        public List<Vector2> LoopVertices { get; set; } = new List<Vector2>();

        /// <summary>闭环链整体偏移（像素，相对节点原点）。</summary>
        [SceneProperty(Category = "Physics", Label = "闭环链整体偏移量", EnabledWhen = "ColliderShape == Loop")]
        public Vector2 LoopOffset { get; set; } = Vector2.Zero;

        /// <summary>
        /// <b>编辑功能入口：生成物理碰撞体</b>（打开对话框）。
        /// <para>
        /// 方法体<b>不执行</b>逻辑——它是"编辑功能"的身份标识（<see cref="SceneActionKind.OpenDialog"/>）：
        /// 参数由编辑器对话框收集、结果由对话框经 <c>SetProperties</c> 写回镜像属性，
        /// 再由 <see cref="SyncColliderFromMirror"/> 落到唯一 Fixture。
        /// </para>
        /// <para>可选能力：**只有节点上挂了 Sprite 或 Text（形状数据源）时**，检查器才显示「生成碰撞体」入口；
        /// 没有它们时入口隐藏、不显示“缺少依赖”提示 —— RigidBody2D 本身不依赖 Sprite，可独立使用（手填镜像属性或代码 AddCollider）。</para>
        /// </summary>
        [SceneAction(
            Label = "生成碰撞体",
            Order = 10,
            Kind = SceneActionKind.OpenDialog,
            RequiresAnyOf = new[] { "StoneEngine.Rendering.Sprites.Sprite", "StoneEngine.Rendering.Text.Text" },
            Optional = true,
            Description = "可选：按 Sprite/Text 的真实轮廓或尺寸近似生成矩形 / 多边形碰撞体（无 Sprite/Text 时隐藏）")]
        public void GenerateCollider()
            => throw new NotSupportedException("「生成碰撞体」是编辑器对话框承载的编辑功能，请勿直接调用；引擎侧请用 AddCollider / WithBox / WithPolygon。");

        /// <summary>
        /// 是否忽略重力（俯视 2D 角色/浮空体标准需求；默认 <see langword="false"/>）。
        /// Dynamic 刚体开启后不受 <see cref="PhysicsController.Gravity"/> 影响，仍受接触/速度驱动。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "忽略重力", EnabledWhen = "Body != null")]
        public bool IgnoreGravity
        {
            get => Body?.IgnoreGravity ?? _pendingIgnoreGravity;
            set
            {
                _pendingIgnoreGravity = value;
                if (Body != null) Body.IgnoreGravity = value;
            }
        }
        private bool _pendingIgnoreGravity;

        /// <summary>
        /// 物理世界中 Body 的位置（像素，世界坐标，已去除形状 <see cref="Offset"/>）。
        /// 未挂载节点时返回 Zero；Body 尚未进入物理世界（未初始化）时，
        /// 以节点 Transform 的世界位置作为真相源返回（与 <see cref="SyncNodeToBody"/> 反向语义一致）。
        /// </summary>
        public Vector2 Position
        {
            get
            {
                if (Body == null)
                {
                    return _mountNode?.Transform.GetWorldPosition2D() ?? Vector2.Zero;
                }
                if (!_isPhysicsInitialized)
                {
                    // Body 已创建但尚未进入物理世界：节点 Transform 是真相源
                    return _mountNode?.Transform.GetWorldPosition2D() ?? Vector2.Zero;
                }
                return Body.Position.ToXna() - Offset;
            }
            set
            {
                if (Body == null) return;
                Body.Position = (value + Offset).ToPhysics();
                Body.Awake = true;
            }
        }

        /// <summary>物理世界中 Body 的旋转（弧度，世界坐标）。</summary>
        public float Rotation
        {
            get => Body?.Rotation ?? 0f;
            set
            {
                if (Body == null) return;
                Body.Rotation = value;
                Body.Awake = true;
            }
        }

        /// <summary>线速度（像素/秒）。</summary>
        public Vector2 LinearVelocity
        {
            get => Body?.LinearVelocity.ToXna() ?? Vector2.Zero;
            set
            {
                if (Body == null) return;
                Body.LinearVelocity = value.ToPhysics();
            }
        }

        /// <summary>角速度（弧度/秒）。</summary>
        public float AngularVelocity
        {
            get => Body?.AngularVelocity ?? 0f;
            set
            {
                if (Body == null) return;
                Body.AngularVelocity = value;
            }
        }

        /// <summary>质量（千克）。Dynamic 刚体根据形状密度自动计算，也可手动设置。</summary>
        [SceneProperty(Category = "Physics", Label = "质量（千克）", EnabledWhen = "Body != null", Min = 0f)]
        public float Mass
        {
            get => Body?.Mass ?? 0f;
            set
            {
                if (Body == null) return;
                // Body 在构造时即已创建，故未进入物理世界时也可先行写入（进 World 后由形状密度复核）
                if (_isPhysicsInitialized) Body.Mass = value;
                else SafeExecute(() => Body.Mass = value);
            }
        }

        /// <summary>是否固定旋转（防止因碰撞/受力产生转动）。</summary>
        [SceneProperty(Category = "Physics", Label = "固定旋转", EnabledWhen = "Body != null")]
        public bool FixedRotation
        {
            get => Body?.FixedRotation ?? false;
            set
            {
                if (Body == null) return;
                // 未初始化时经 SafeExecute：Body.World 有效则立即生效，否则入队待初始化补跑
                if (_isPhysicsInitialized) Body.FixedRotation = value;
                else SafeExecute(() => Body.FixedRotation = value);
            }
        }

        /// <summary>是否唤醒（睡眠刚体会不参与物理模拟，受力/碰撞会自动唤醒）。</summary>
        [SceneProperty(Category = "Physics", Label = "唤醒", EnabledWhen = "Body != null")]
        public bool IsAwake
        {
            get => Body?.Awake ?? false;
            set
            {
                if (Body == null) return;
                if (_isPhysicsInitialized) Body.Awake = value;
                else SafeExecute(() => Body.Awake = value);
            }
        }

        /// <summary>线性阻尼（空气阻力，0=无阻尼）。</summary>
        [SceneProperty(Category = "Physics", Label = "线性阻尼", EnabledWhen = "Body != null", Min = 0f)]
        public float LinearDamping
        {
            get => Body?.LinearDamping ?? 0f;
            set
            {
                if (Body == null) return;
                if (_isPhysicsInitialized) Body.LinearDamping = value;
                else SafeExecute(() => Body.LinearDamping = value);
            }
        }

        /// <summary>角阻尼。</summary>
        [SceneProperty(Category = "Physics", Label = "角阻尼", EnabledWhen = "Body != null", Min = 0f)]
        public float AngularDamping
        {
            get => Body?.AngularDamping ?? 0f;
            set
            {
                if (Body == null) return;
                if (_isPhysicsInitialized) Body.AngularDamping = value;
                else SafeExecute(() => Body.AngularDamping = value);
            }
        }

        /// <summary>弹性系数（恢复系数，0=完全非弹性，1=完全弹性）。作用于唯一 Fixture。</summary>
        [SceneProperty(Category = "Physics", Label = "弹性系数", EnabledWhen = "Fixture != null", Min = 0, Max = 1)]
        public float Restitution
        {
            get => Fixture?.Restitution ?? _lastRestitution;
            set
            {
                // ★ 缓存最后一次写入值：夹具重建（SyncColliderFromMirror 换形状）后新 Fixture 是空对象，
                //   没有这个缓存重放就会一律回到默认值。
                _lastRestitution = value;
                if (Fixture != null) Fixture.Restitution = value;
                else SafeExecute(() => { if (Fixture != null) Fixture.Restitution = value; });
            }
        }
        private float _lastRestitution;

        /// <summary>摩擦系数（0=光滑，1=粗糙）。作用于唯一 Fixture。</summary>
        [SceneProperty(Category = "Physics", Label = "摩擦系数", EnabledWhen = "Fixture != null", Min = 0, Max = 1)]
        public float Friction
        {
            get => Fixture?.Friction ?? _lastFriction;
            set
            {
                _lastFriction = value;   // ★ 见 Restitution：重建后重放
                if (Fixture != null) Fixture.Friction = value;
                else SafeExecute(() => { if (Fixture != null) Fixture.Friction = value; });
            }
        }
        private float _lastFriction = 0.2f;   // 与 Aether 夹具默认值一致

        /// <summary>
        /// 是否为传感器（触发器）：true=只触发碰撞事件不产生物理响应（两物体互相穿透）。
        /// 常用于实现"进入检测区触发剧情"、"拾取物品"等需要检测但不阻挡的效果。
        /// 注意：修改此属性会立即生效，不必重新添加碰撞体。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "作为传感器", EnabledWhen = "Fixture != null")]
        public bool IsSensor
        {
            get => Fixture?.IsSensor ?? _lastIsSensor;
            set
            {
                _lastIsSensor = value;   // ★ 见 Restitution：重建后重放
                if (Fixture != null) Fixture.IsSensor = value;
                else SafeExecute(() => { if (Fixture != null) Fixture.IsSensor = value; });
            }
        }
        private bool _lastIsSensor;

        /// <summary>
        /// 单边碰撞（one-way）：仅阻挡"从上方落下"的动态体；动态体正在向上穿越时放行
        /// （Y-down 坐标，对端 <see cref="LinearVelocity"/>.Y &lt; -<see cref="OneWayMinUpwardSpeed"/>）。
        /// 典型用途：平台跳跃的"单向薄板"（从下方可跳穿、上方可站立）。
        /// 实现机制：Aether OnCollision 在 PreSolve 阶段每帧调用，向上穿越期间每帧禁用该接触，
        /// 速度转正（下落）或归零（站立）后接触自然恢复。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "单向碰撞")]
        public bool OneWay { get; set; }

        /// <summary>
        /// <see cref="OneWay"/> 的判定阈值（像素/秒）：对端向上速度超过该值才放行穿越。
        /// 需大于静止刚体的速度抖动、小于预期的跳跃上升速度；默认 1。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "单向碰撞判定阈值", EnabledWhen = "OneWay == true", Min = 1f, Step = 0.1f)]
        public float OneWayMinUpwardSpeed { get; set; } = 1f;

        /// <summary>
        /// 本刚体自身的碰撞层（属于哪些层）。默认 <see cref="CollisionCategory.Default"/>。
        /// 可位或组合，表示"我同时归属于 A 层和 B 层"。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "所属碰撞层", EnabledWhen = "Fixture != null")]
        public CollisionCategory CollisionCategories
        {
            get => Fixture != null ? (CollisionCategory)Fixture.CollisionCategories : _cachedCategories;
            set
            {
                _cachedCategories = value;
                _categoriesExplicitlySet = true;
                if (Fixture != null) Fixture.CollisionCategories = (Category)value;
                else SafeExecute(() => { if (Fixture != null) Fixture.CollisionCategories = (Category)_cachedCategories; });
            }
        }

        /// <summary>
        /// 本刚体可以与哪些层发生碰撞（位掩码）。默认 <see cref="CollisionCategory.All"/>（与所有层碰撞）。
        /// 设为 None=0 表示"幽灵"（不与任何层碰撞，但仍可参与传感器/事件）。
        /// 判定规则：A.Categories &amp; B.CollidesWith 非空 且  B.Categories &amp; A.CollidesWith 非空 → 两物体可碰撞。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "参与碰撞层")]
        public CollisionCategory CollidesWith
        {
            get => Fixture != null ? (CollisionCategory)Fixture.CollidesWith : _cachedCollidesWith;
            set
            {
                _cachedCollidesWith = value;
                _collidesWithExplicitlySet = true;
                if (Fixture != null) Fixture.CollidesWith = (Category)value;
                else SafeExecute(() => { if (Fixture != null) Fixture.CollidesWith = (Category)_cachedCollidesWith; });
            }
        }

        /// <summary>
        /// 便捷方法：同时设置所属层与可碰撞层。等价于依次设置 CollisionCategories 和 CollidesWith。
        /// </summary>
        public RigidBody2D SetCollisionLayers(CollisionCategory categories, CollisionCategory collidesWith)
        {
            CollisionCategories = categories;
            CollidesWith = collidesWith;
            return this;
        }

        /// <summary>挂载该刚体的节点（只读）。Mount(Node) 后自动赋值。</summary>
        public Node MountNode => _mountNode;

        /// <summary><see cref="Enabled"/> 变化时触发。</summary>
        public event EventHandler<EventArgs> EnabledChanged;

        /// <summary>组件 Dispose 时触发。</summary>
        public event EventHandler<EventArgs> Disposed;

        // ==================== 碰撞事件 ====================

        /// <summary>
        /// 开始接触：当本刚体的 Fixture 首次与另一 Fixture 产生接触时触发（每对刚体仅触发一次，直到分离后再次接触）。
        /// 在回调中设置 <see cref="Collision2DEventArgs.IgnoreCollision"/> = true 可让两物体互相穿透（忽略本次碰撞响应）。
        /// </summary>
        public event EventHandler<Collision2DEventArgs> CollisionEnter;

        /// <summary>
        /// 持续接触：当本刚体与另一刚体仍在接触时，每帧物理 Step 后触发一次。
        /// 可用于实现"站在平台上持续扣血"、"压力板持续激活"等逻辑。
        /// 此阶段设置 IgnoreCollision=true 仍可跳过本次接触的物理响应（双方任一设置即可）。
        /// </summary>
        public event EventHandler<Collision2DEventArgs> CollisionStay;

        /// <summary>
        /// 结束接触：当两 Fixture 不再接触时触发（与 CollisionEnter 成对）。
        /// </summary>
        public event EventHandler<Collision2DEventArgs> CollisionExit;

        /// <summary>当前帧正在接触的其他刚体集合（用于去重，防止同一对接触重复触发 Enter）。</summary>
        private readonly HashSet<RigidBody2D> _currentContacts = new();

        /// <summary>
        /// 获取当前正在接触的所有刚体的快照集合（只读）。
        /// 可用于检查"是否站在地上"等逻辑。
        /// </summary>
        public IReadOnlyCollection<RigidBody2D> CurrentContacts => _currentContacts;

        // ==================== 构造 ====================

        /// <summary>
        /// 创建刚体组件（默认未启用，挂载节点并进入场景后自动启用注册）。
        /// 之后用链式 API 配置：<c>AsDynamic()/AsStatic()/AsKinematic()</c>、<c>WithBox/WithCircle/WithPolygon</c>、
        /// <c>SetCollisionLayers(...)</c>、<c>SetMaterial(...)</c> 等。
        /// </summary>
        public RigidBody2D()
        {
            Body = new Body();
            _enabled = false;
        }

        /// <summary>便捷构造：同时指定初始世界位置（像素）、旋转、类型，等价于 new RigidBody2D() + AsXxx() + SetPosition。</summary>
        public RigidBody2D(Vector2 positionPx, float rotationRad = 0f, BodyType bodyType = BodyType.Dynamic, float mass = 1f) : this()
        {
            Position = positionPx;
            Rotation = rotationRad;
            _pendingBodyType = bodyType;
            if (bodyType == BodyType.Dynamic && mass > 0f)
            {
                SafeExecute(() => Body.Mass = mass);
            }
        }

        // ==================== IComponent 生命周期 ====================

        /// <summary>初始化（<see cref="IInitializable"/> 外部面）：委托 <see cref="InitializeCore"/>。</summary>
        void IInitializable.Initialize() => InitializeCore();

        /// <summary>初始化（内部驱动面）：委托 <see cref="InitializeCore"/>。</summary>
        void IInitializableDriver.Initialize() => InitializeCore();

        /// <summary>启用组件并把节点作为 Tag（由组件系统的挂载链调用）。</summary>
        private void InitializeCore()
        {
            Enabled = true;
            if (_mountNode != null)
            {
                Tag = _mountNode;
            }
            if (_mountNode?.Name == "Enemy")
                Console.WriteLine($"[RBDebug] Initialize: '{_mountNode.Name}' Enabled=true, nodePos={_mountNode.Transform.GetWorldPosition2D()}, bodyPos={Body?.Position.ToXna()}");
        }

        /// <summary>挂载到节点（重复挂载会抛异常）。挂载后若已启用则立即注册到场景物理世界。</summary>
        /// <param name="node">目标节点。</param>
        /// <exception cref="InvalidOperationException">组件已挂载在其他节点时抛出。</exception>
        /// <exception cref="ArgumentNullException"><paramref name="node"/> 为 null 时抛出。</exception>
        public void Mount(Node node)
        {
            if (_mountNode != null)
                throw new InvalidOperationException($"Component '{ClassName}' 已挂载在节点 '{_mountNode.Name}' 上，不能重复挂载。");
            _mountNode = node ?? throw new ArgumentNullException(nameof(node));

            // 若已经 Enabled，则在 Mount 时补注册
            if (Enabled) TryRegisterToScenePhysics();
        }

        private void OnEnable()
        {
            if (_mountNode != null) TryRegisterToScenePhysics();
        }

        private void OnDisable()
        {
            TryUnregisterFromScenePhysics();
        }

        /// <summary>释放组件：从物理世界解绑并触发 <see cref="Disposed"/>。</summary>
        public void Dispose()
        {
            Disposing(true);
            GC.SuppressFinalize(this);
        }

        private void Disposing(bool disposing)
        {
            if (disposing)
            {
                TryUnregisterFromScenePhysics();
            }
            OnDisposed(this, EventArgs.Empty);
        }

        private void OnDisposed(object sender, EventArgs e) => Disposed?.Invoke(sender, e);

        // ==================== 与 Scene 物理世界的绑定/解绑定 ====================

        internal void BindToScenePhysics(ScenePhysicsBinding binding)
        {
            _binding = binding;
            InitializePhysics();
        }

        internal void UnbindFromScenePhysics()
        {
            // 场景解绑时记住当前生效的刚体类型，供再次进入场景、Unbind 之后重新走
            // InitializePhysics 时沿用。否则 _pendingBodyType 已在首次初始化时被消费为 null，
            // 重新初始化会落到默认分支 desired = BodyType.Dynamic，把 Static 地面等重置成
            // 动态体 → 切回 TestScene 时地板受重力坠落。
            _pendingBodyType = Body?.BodyType ?? _pendingBodyType;
            var binding = _binding;
            _binding = null;
            _isPhysicsInitialized = false;
            _currentContacts.Clear();
            DetachFixtureCallbacks();
            if (binding == null) return;
            try
            {
                if (Body != null && binding.World.BodyList.Contains(Body))
                {
                    binding.World.Remove(Body);
                }
            }
            catch { /* ignore */ }
        }

        /// <summary>
        /// 由 Node 框架在"当前节点第一次进入有 OwnerScene 的子树"时调用。
        /// 解决 AddComponent 先于 AddChild 的时序下，TryRegisterToScenePhysics 因 scene==null 永久失败的问题。
        /// </summary>
        public void NotifySceneOwnerAvailable()
        {
            TryRegisterToScenePhysics(force: true);
        }

        private void TryRegisterToScenePhysics(bool force = false)
        {
            var scene = _mountNode?.OwnerScene;
            if (scene == null)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[RigidBody2D] 节点 '{_mountNode?.Name ?? "<未挂载>"}' 的 OwnerScene 为 null，暂不注册到物理世界，待进入场景后自动补注册。");
                return;
            }
            var binding = PhysicsController.ForScene(scene, createIfMissing: false);
            if (binding == null && PhysicsController.Instance != null)
            {
                binding = PhysicsController.ForScene(scene, createIfMissing: true);
            }
            if (binding == null)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[RigidBody2D] 节点 '{_mountNode?.Name}' 的 ScenePhysicsBinding 尚未就绪（PhysicsController 未创建），延迟注册。");
                return;
            }
            // 已经注册过（_binding 非空）且不强制重登时直接跳过
            if (_binding != null && !force) return;

            try
            {
                binding.Physics.Register(this);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[RigidBody2D] 节点 '{_mountNode?.Name}' 注册到物理世界失败：{ex.Message}，后续会在 OnEnable/Notify 时重试。");
            }
        }

        private void TryUnregisterFromScenePhysics()
        {
            // 优先使用本地已经缓存的 _binding：
            // 原因：如果节点已经被 Node.OnReturnedToPool → parent.RemoveChild(this) 从父链上摘掉，
            // rb.MountNode.OwnerScene 会因为向上递归找不到根的 _ownerScene 而返回 null →
            // PhysicsController.Unregister(rb) 通过 scene 查 binding 必然失败，Body 就永远留在
            // World.BodyList 里被求解。直接用绑定过的 _binding 绕开场景查表、100% 能正确解绑。
            var binding = _binding;
            if (binding != null)
            {
                // 仍走 PhysicsController.Unregister 的正式入口（会从 TrackedBodies 移除），
                // 但它找不到 scene 时会由我们兜底手动解绑。
                var scene = _mountNode?.OwnerScene;
                ScenePhysicsBinding viaScene = null;
                if (scene != null)
                {
                    viaScene = PhysicsController.ForScene(scene, createIfMissing: false);
                }
                if (viaScene != null && ReferenceEquals(viaScene, binding))
                {
                    // 常规路径：注册/注销都通过 controller，状态一致。
                    viaScene.Physics.Unregister(this);
                    // 保险：Unregister 内部已经调 UnbindFromScenePhysics，
                    // 但为了防止未来版本移除该调用，这里兜底一次（UnbindFromScenePhysics 内部是幂等的
                    // 因为 _binding 被置为 null 后第二次会提前 return）。
                    if (_binding != null) UnbindFromScenePhysics();
                }
                else
                {
                    // 节点已脱离场景（OwnerScene=null）或 binding 不匹配 → 直接用本地 binding 解绑，
                    // 同步从 TrackedBodies 移除，避免 World.Remove 的顺序问题。
                    try { binding.TrackedBodies.Remove(this); } catch { }
                    UnbindFromScenePhysics();
                }
                return;
            }

            // _binding 本来就是 null（从未成功注册过），但仍尝试通过 controller 清理一下，
            // 避免注册到一半、_binding 还没来得及赋值但 Body 已进入 World 的竞态。
            if (_mountNode?.OwnerScene != null)
            {
                var fallbackBinding = PhysicsController.ForScene(_mountNode.OwnerScene, createIfMissing: false);
                if (fallbackBinding != null)
                {
                    if (fallbackBinding.TrackedBodies.Remove(this))
                    {
                        UnbindFromScenePhysics();
                    }
                }
            }
        }

        // ==================== 延迟初始化 & 链式 API ====================

        internal void InitializePhysics()
        {
            if (_isPhysicsInitialized) return;
            if (_binding?.World == null || Body == null) return;
            // 注意：不能再判断 Body.World != null 就 return！
            // 因为 PhysicsController.Register() 的流程是：先 World.Add(rb.Body)（此时 Body.World 被赋值）
            // 再调 BindToScenePhysics → InitializePhysics；如果一进来就因为 Body.World!=null 提前 return，
            // 会导致 _isPhysicsInitialized 永远 false，_pendingOps 里的 WithCircle/AsDynamic 永远不执行
            // → Fixture 为 null，BodyType 保持 Aether 默认的 Static，小球就不会动。

            // 先设置好 BodyType 再创建 Fixture/处理 pending，这样 CreateXxx 能按 Static/Dynamic 正确初始化质量。
            BodyType desired = BodyType.Dynamic;
            if (_pendingBodyType.HasValue)
            {
                desired = _pendingBodyType.Value;
                _pendingBodyType = null;
            }
            Body.BodyType = desired;
            // _isPhysicsInitialized = true 必须放在队列执行前面：
            // 队列里的 SafeExecute 会再判断一次 _isPhysicsInitialized，否则会再次入队（死循环）
            _isPhysicsInitialized = true;
            while (_pendingOps.Count > 0) _pendingOps.Dequeue()();
            // Dynamic 且 Mass 未手动设置时（Mass<=0 或未配形状时会为 0），等 AddFixture 后引擎会基于形状密度自动计算；
            // 如果没有 Fixture 也没手动 Mass，给个默认 1kg。
            if (Body.BodyType == BodyType.Dynamic && Body.Mass <= 0f && Fixture == null)
            {
                Body.Mass = 1f;
            }

            // ★ 镜像属性 → 夹具：覆盖「场景装载 / Play 重建 / 对象池预热」三条路径。
            //   SceneBuilder 无需任何物理知识（它只填 [SceneProperty] 镜像值），分层保持不变。
            SyncColliderFromMirror();
        }

        private void SafeExecute(Action action)
        {
            // 只要 Body.World 已经绑定到物理世界，就立即执行；不强制 _isPhysicsInitialized=true
            // 原因：InitializePhysics() 被调用是在 BindToScenePhysics 里，但在那之前 World.Add(body) 已经
            // 让 Body.World 有效了，用户在 AddComponent 返回后链式调用的 WithBox/WithCircle/AsDynamic 必须
            // 能立刻生效（否则进队列但 InitializePhysics 第三行早退出导致队列永远不处理）。
            if (Body?.World != null)
            {
                // 保证 _isPhysicsInitialized 同步为 true，避免后续逻辑判断不一致
                if (!_isPhysicsInitialized && _binding != null) _isPhysicsInitialized = true;
                action();
            }
            else _pendingOps.Enqueue(action);
        }

        // ==================== 形状/类型链式设置 ====================

        /// <summary>链式设置：刚体类型为 Dynamic（受重力/力/碰撞影响，物理写回 Transform）。</summary>
        public RigidBody2D AsDynamic() { SafeExecute(() => Body.BodyType = BodyType.Dynamic); return this; }

        /// <summary>链式设置：刚体类型为 Static（完全不移动，如地面/墙体）。</summary>
        public RigidBody2D AsStatic() { SafeExecute(() => Body.BodyType = BodyType.Static); return this; }

        /// <summary>链式设置：刚体类型为 Kinematic（可编程移动但不受力，如移动平台）。</summary>
        public RigidBody2D AsKinematic() { SafeExecute(() => Body.BodyType = BodyType.Kinematic); return this; }

        /// <summary>链式设置：唤醒刚体（参与物理模拟）。</summary>
        public RigidBody2D WithAwake() { SafeExecute(() => Body.Awake = true); return this; }

        /// <summary>链式设置：让刚体进入睡眠（暂停模拟，被碰撞/受力自动唤醒）。</summary>
        public RigidBody2D WithSleep() { SafeExecute(() => Body.Awake = false); return this; }

        // --- 兼容旧链式 API（保持原来的调用方式不变）：WithBox/WithCircle/SetMaterial ---

        /// <summary>旧 API 兼容：添加矩形碰撞体（像素单位）。等价于 AddCollider(new BoxCollider2D(width, height))。</summary>
        public RigidBody2D WithBox(float width, float height, float density = 1f)
            => AddCollider(new BoxCollider2D(width, height) { Density = density });
        public RigidBody2D WithBox(float width, float height, AetherVector2 offset, float density = 1f)
            => AddCollider(new BoxCollider2D(width, height) { Density = density, Offset = offset.ToXna() });

        /// <summary>旧 API 兼容：添加圆形碰撞体（像素半径）。等价于 AddCollider(new CircleCollider2D(radius))。</summary>
        public RigidBody2D WithCircle(float radius, float density = 1f)
            => AddCollider(new CircleCollider2D(radius) { Density = density });
        public RigidBody2D WithCircle(float radius, AetherVector2 offset, float density = 1f)
            => AddCollider(new CircleCollider2D(radius) { Density = density, Offset = offset.ToXna() });

        /// <summary>添加多边形碰撞体（像素单位顶点）。等价于 AddCollider(new PolygonCollider2D(vertices))。</summary>
        public RigidBody2D WithPolygon(Vector2[] vertices, float density = 1f)
            => AddCollider(new PolygonCollider2D(vertices) { Density = density });
        public RigidBody2D WithPolygon(Vector2[] vertices, Vector2 offset, float density = 1f)
            => AddCollider(new PolygonCollider2D(vertices) { Density = density, Offset = offset });

        /// <summary>
        /// 添加<b>闭环链</b>碰撞体（像素单位顶点，可凹）。等价于
        /// <c>AddCollider(new LoopCollider2D(vertices))</c>。
        /// <para>链无质量（<c>Density = 0</c>）⇒ 请配合静态/运动学刚体使用（瓦片地图碰撞即此形态）。</para>
        /// </summary>
        public RigidBody2D WithLoop(Vector2[] vertices)
            => AddCollider(new LoopCollider2D(vertices));
        public RigidBody2D WithLoop(Vector2[] vertices, Vector2 offset)
            => AddCollider(new LoopCollider2D(vertices) { Offset = offset });

        /// <summary>
        /// 让"形状镜像属性"与本体形状<b>互斥</b>：<paramref name="keep"/> 之外的形状参数一律清空。
        /// <para>
        /// ★★ 为什么必须有（2026-10-16 根因取证）：<see cref="BoxSize"/>（默认 16×16）/
        /// <see cref="CircleRadius"/>（默认 8）等镜像是<b>带默认值</b>的普通属性，而
        /// <c>AddCollider(Loop/Polygon/Circle)</c> 只写"自己这一份" ⇒ 非盒形状上残留 16×16 的 BoxSize。
        /// 任何<b>按数据分支</b>的消费者（编辑器碰撞轮廓的"盒分支"、碰撞 Gizmo 的命中测试）都会把它当真
        /// ⇒ 在大多边形上多画一个 16×16 的"幻影盒"（用户可见症状：Union 合并后的大多边形内部出现竖线）。
        /// </para>
        /// <para>只动"形状参数"；碰撞层/材质/刚体类型等与形状无关的配置不受影响。</para>
        /// </summary>
        private void EnsureShapeMirrorsExclusive(ColliderShapeType keep)
        {
            if (keep != ColliderShapeType.Box)
            {
                BoxSize = Vector2.Zero;
                BoxOffset = Vector2.Zero;
            }
            if (keep != ColliderShapeType.Circle)
            {
                CircleRadius = 0f;
                CircleOffset = Vector2.Zero;
            }
            if (keep != ColliderShapeType.Polygon)
            {
                PolygonVertices = new List<Vector2>();
                PolygonOffset = Vector2.Zero;
            }
            if (keep != ColliderShapeType.Loop)
            {
                LoopVertices = new List<Vector2>();
                LoopOffset = Vector2.Zero;
            }
        }

        /// <summary>旧 API 兼容：AddCollider(BoxCollider2D) 语义。</summary>
        public RigidBody2D AddCollider(BoxCollider2D box)
        {
            if (Fixture != null)
                throw new InvalidOperationException("RigidBody2D 只能拥有一个 Fixture/形状，已添加过形状，不能重复添加。");
            BoxSize = box.Size;
            BoxOffset = box.Offset;
            ColliderShape = ColliderShapeType.Box;
            EnsureShapeMirrorsExclusive(ColliderShapeType.Box);
            SafeExecute(() =>
            {
                if (Fixture != null) return;
                float wMeters = box.Size.X * PhysicsController.MetersPerPixel;
                float hMeters = box.Size.Y * PhysicsController.MetersPerPixel;
                var offsetMeters = box.Offset.ToPhysics();
                Fixture = Body.CreateRectangle(wMeters, hMeters, box.Density, offsetMeters);
                Fixture.Tag = this;
                AttachFixtureCallbacks();
                SyncCachedCollisionLayersToFixture();
                ReapplyFixtureMaterial();
                RememberInstalledShape(ColliderShapeType.Box, null, box.Offset, 0f, box.Size);
            });
            return this;
        }

        /// <summary>旧 API 兼容：AddCollider(CircleCollider2D) 语义。</summary>
        public RigidBody2D AddCollider(CircleCollider2D circle)
        {
            if (Fixture != null)
                throw new InvalidOperationException("RigidBody2D 只能拥有一个 Fixture/形状，已添加过形状，不能重复添加。");
            CircleRadius = circle.Radius;
            CircleOffset = circle.Offset;
            ColliderShape = ColliderShapeType.Circle;
            EnsureShapeMirrorsExclusive(ColliderShapeType.Circle);
            SafeExecute(() =>
            {
                if (Fixture != null) return;
                float rMeters = circle.Radius * PhysicsController.MetersPerPixel;
                var offsetMeters = circle.Offset.ToPhysics();
                Fixture = Body.CreateCircle(rMeters, circle.Density, offsetMeters);
                Fixture.Tag = this;
                AttachFixtureCallbacks();
                SyncCachedCollisionLayersToFixture();
                ReapplyFixtureMaterial();
                RememberInstalledShape(ColliderShapeType.Circle, null, circle.Offset, circle.Radius);
            });
            return this;
        }

        /// <summary>添加多边形碰撞体：顶点自动转为物理米坐标，Aether 内部会做凸化/三角剖分。</summary>
        public RigidBody2D AddCollider(PolygonCollider2D polygon)
        {
            if (Fixture != null)
                throw new InvalidOperationException("RigidBody2D 只能拥有一个 Fixture/形状，已添加过形状，不能重复添加。");

            // ★ 与 Box/Circle 对称：在 SafeExecute 之外立即回填镜像属性（编辑器立刻可见、场景可落盘）
            PolygonVertices = new List<Vector2>(polygon.Vertices);
            PolygonOffset = polygon.Offset;
            ColliderShape = ColliderShapeType.Polygon;
            EnsureShapeMirrorsExclusive(ColliderShapeType.Polygon);

            SafeExecute(() =>
            {
                if (Fixture != null) return;
                Fixture = Body.CreatePolygon(ToAetherVertices(polygon.Vertices, polygon.Offset), polygon.Density);
                Fixture.Tag = this;
                AttachFixtureCallbacks();
                SyncCachedCollisionLayersToFixture();
                ReapplyFixtureMaterial();
                RememberInstalledShape(ColliderShapeType.Polygon, PolygonVertices, polygon.Offset, 0f);
            });
            return this;
        }

        /// <summary>
        /// 添加<b>闭环链</b>碰撞体：顶点转物理米坐标后交 <c>Body.CreateLoopShape</c>
        /// （<b>凹形精确表达、段数不限</b>；与 <c>CreatePolygon</c> 的静默凸包化相对）。
        /// </summary>
        /// <remarks>
        /// 链形状<b>无面积/质量</b>（Aether 对其不计算质量），故不接收 density 参数。
        /// 顶点表要求：≥3 个、不重复首点（重复会自动去掉）、不自交、轴对齐与否均可。
        /// </remarks>
        public RigidBody2D AddCollider(LoopCollider2D loop)
        {
            if (Fixture != null)
                throw new InvalidOperationException("RigidBody2D 只能拥有一个 Fixture/形状，已添加过形状，不能重复添加。");

            // ★ 与 Box/Circle/Polygon 对称：在 SafeExecute 之外立即回填镜像属性（编辑器立刻可见、场景可落盘）
            LoopVertices = new List<Vector2>(loop.Vertices);
            LoopOffset = loop.Offset;
            ColliderShape = ColliderShapeType.Loop;
            // ★★ 归零其它形状镜像：否则默认 BoxSize=16×16 会留在环体上 ⇒ 编辑器轮廓多画"幻影盒"
            //   （Union 大多边形里的"分缝线"，2026-10-16 根因）。
            EnsureShapeMirrorsExclusive(ColliderShapeType.Loop);

            SafeExecute(() =>
            {
                if (Fixture != null) return;
                var verts = NormalizeLoopVertices();
                if (verts.Count < 3)
                {
                    DebugLog.Warn($"[RigidBody2D] 闭环链顶点不足 3 个（{verts.Count}），已跳过夹具创建");
                    return;
                }
                Fixture = Body.CreateLoopShape(ToAetherVertices(verts, loop.Offset));
                Fixture.Tag = this;
                AttachFixtureCallbacks();
                SyncCachedCollisionLayersToFixture();
                ReapplyFixtureMaterial();
                RememberInstalledShape(ColliderShapeType.Loop, verts, loop.Offset, 0f);
            });
            return this;
        }

        // ==================== 镜像属性 → Fixture 桥接（编辑器写入镜像属性的唯一生效路径）====================

        /// <summary>上次安装夹具时用到的形状描述（用于"镜像属性是否与实际夹具一致"的纯比较）。</summary>
        private struct InstalledShape
        {
            public ColliderShapeType Kind;
            public Vector2 Size;        // Box
            public float Radius;        // Circle
            public Vector2 Offset;      // Box / Circle / Polygon
            public List<Vector2> Vertices;   // Polygon（快照）
        }

        private InstalledShape _installed;
        private bool _hasInstalled;

        /// <summary>
        /// <b>按镜像属性创建 / 替换唯一 Fixture</b>（<b>夹具创建的唯一真源</b>：链式 API 与场景装载最终都落到这里）。
        /// <para>
        /// 幂等：镜像属性与当前夹具一致时什么都不做（不重建 Body、不进物理世界）。
        /// </para>
        /// <para>
        /// ★ 为什么需要它：镜像属性（<see cref="ColliderShape"/> 等）是场景 JSON 里唯一持久化的形状描述，
        /// 此前<b>没有任何代码</b>消费它们创建夹具 ⇒ 编辑器摆的形状只有 Gizmo 可见、没有物理效果。
        /// </para>
        /// </summary>
        /// <summary>首次选定形状/镜像尺寸缺失时的基础默认值（2026-12-22：不再保留被 None 归零后的 0）。</summary>
        private void ApplyDefaultShapeSizeIfEmpty()
        {
            const float Base = 100f;
            switch (ColliderShape)
            {
                case ColliderShapeType.Box:
                    if (BoxSize.X <= 0f || BoxSize.Y <= 0f) BoxSize = new Vector2(Base, Base);
                    break;
                case ColliderShapeType.Circle:
                    if (CircleRadius <= 0f) CircleRadius = Base;
                    break;
                case ColliderShapeType.Polygon:
                    if (PolygonVertices == null || PolygonVertices.Count < 3)
                        PolygonVertices = new List<Vector2> { new(-Base * 0.5f, -Base * 0.5f), new(Base * 0.5f, -Base * 0.5f), new(Base * 0.5f, Base * 0.5f), new(-Base * 0.5f, Base * 0.5f) };
                    break;
                case ColliderShapeType.Loop:
                    if (LoopVertices == null || LoopVertices.Count < 3)
                        LoopVertices = new List<Vector2> { new(-Base * 0.5f, -Base * 0.5f), new(Base * 0.5f, -Base * 0.5f), new(Base * 0.5f, Base * 0.5f), new(-Base * 0.5f, Base * 0.5f) };
                    break;
            }
        }

        public void SyncColliderFromMirror()
        {
            if (Body == null) return;
            // ★★ 装配即归一（唯一收口点，覆盖场景装载 / Play 重建 / 对象池预热 / 编辑器写属性四条路径）：
            //   镜像属性按形状互斥 —— 旧场景文件里"Loop + 残留 BoxSize=16×16"是**合法读入**的，
            //   不在这里清掉的话"幻影盒"会跟着场景文件一直传播（编辑器碰撞轮廓每帧都多画一个盒，
            //   用户可见症状 = Union 大多边形内部多一条竖线）。见 EnsureShapeMirrorsExclusive。
            EnsureShapeMirrorsExclusive(ColliderShape);
            // 第一次确认形状（None → Box/Circle/Polygon/Loop）时镜像尺寸已被清成 0：补基础值 100，
            // 否则夹具创建直接报“尺寸非法”被跳过，Gizmo 也看不到形状。
            ApplyDefaultShapeSizeIfEmpty();
            if (Fixture == null) { EnsureFixtureFromMirror(); return; }
            if (FixtureMatchesMirror()) return;
            RebuildFixtureFromMirror();
        }

        /// <summary>镜像属性与已安装夹具是否一致（纯比较，不碰物理世界）。</summary>
        private bool FixtureMatchesMirror()
        {
            if (!_hasInstalled) return false;
            if (_installed.Kind != ColliderShape) return false;

            switch (ColliderShape)
            {
                case ColliderShapeType.Box:
                    return _installed.Size == BoxSize && _installed.Offset == BoxOffset;
                case ColliderShapeType.Circle:
                    return Math.Abs(_installed.Radius - CircleRadius) < 1e-4f && _installed.Offset == CircleOffset;
                case ColliderShapeType.Polygon:
                    return _installed.Offset == PolygonOffset && VerticesEqual(_installed.Vertices, PolygonVertices);
                case ColliderShapeType.Loop:
                    // ★ 镜像侧先归一（去相邻重复点 / 去闭合重复首点）再比较：安装侧存的就是归一表，
                    //   否则"镜像里带重复点"会让每次同步都判定不一致 ⇒ 无谓地反复重建整个 Body。
                    return _installed.Offset == LoopOffset
                        && VerticesEqual(_installed.Vertices, NormalizeVertices(LoopVertices, dropClosingDuplicate: true));
                default:
                    // None：镜像声明"没有形状" ⇒ 只有当前确实没有夹具才算一致；
                    //   ★ 否则必须走重建分支把夹具拆掉，否则 ColliderShape 改成 None 会留下"看不见的墙"
                    //   （这正是 SyncColliderFromMirror 存在的意义之一：镜像即真相）。
                    return Fixture == null;
            }
        }

        /// <summary>按 <see cref="ColliderShape"/> 创建夹具（经 <see cref="SafeExecute"/>：未进物理世界时自动排队）。</summary>
        private void EnsureFixtureFromMirror()
        {
            switch (ColliderShape)
            {
                case ColliderShapeType.Box:
                    if (BoxSize.X <= 0f || BoxSize.Y <= 0f)
                    {
                        DebugLog.Warn($"[RigidBody2D] 矩形尺寸非法（{BoxSize}），已跳过夹具创建");
                        return;
                    }
                    SafeExecute(() => InstallFixtureUnchecked(() => Body.CreateRectangle(
                        BoxSize.X * PhysicsController.MetersPerPixel,
                        BoxSize.Y * PhysicsController.MetersPerPixel,
                        1f, BoxOffset.ToPhysics()), ColliderShapeType.Box, null, BoxOffset, 0f, BoxSize));
                    break;

                case ColliderShapeType.Circle:
                    if (CircleRadius <= 0f)
                    {
                        DebugLog.Warn($"[RigidBody2D] 圆半径非法（{CircleRadius}），已跳过夹具创建");
                        return;
                    }
                    SafeExecute(() => InstallFixtureUnchecked(() => Body.CreateCircle(
                        CircleRadius * PhysicsController.MetersPerPixel,
                        1f, CircleOffset.ToPhysics()), ColliderShapeType.Circle, null, CircleOffset, CircleRadius));
                    break;

                case ColliderShapeType.Polygon:
                    var verts = NormalizePolygonVertices();
                    if (verts.Count < 3)
                    {
                        DebugLog.Warn($"[RigidBody2D] 多边形顶点不足 3 个（{verts.Count}），已跳过夹具创建");
                        return;
                    }
                    SafeExecute(() => InstallFixtureUnchecked(
                        () => Body.CreatePolygon(ToAetherVertices(verts, PolygonOffset), 1f),
                        ColliderShapeType.Polygon, verts, PolygonOffset, 0f));
                    break;

                case ColliderShapeType.Loop:
                    var loopVerts = NormalizeLoopVertices();
                    if (loopVerts.Count < 3)
                    {
                        DebugLog.Warn($"[RigidBody2D] 闭环链顶点不足 3 个（{loopVerts.Count}），已跳过夹具创建");
                        return;
                    }
                    SafeExecute(() => InstallFixtureUnchecked(
                        () => Body.CreateLoopShape(ToAetherVertices(loopVerts, LoopOffset)),
                        ColliderShapeType.Loop, loopVerts, LoopOffset, 0f));
                    break;

                case ColliderShapeType.None:
                    // 形状被清空：无夹具可建（"拆掉已有夹具"由 SyncColliderFromMirror 的重建分支负责，
                    //   这里绝不能再回调重建 —— 否则会自我递归）。
                    break;
            }
        }

        /// <summary>
        /// 创建夹具并挂回调 / 同步碰撞层 / 重放材质（<b>不经过</b> <c>AddCollider</c>，因此不会撞"已有 Fixture"抛异常）。
        /// </summary>
        private void InstallFixtureUnchecked(Func<Fixture> create, ColliderShapeType kind,
            List<Vector2>? vertices, Vector2 offset, float radius, Vector2 size = default)
        {
            if (Fixture != null) return;
            Fixture = create();
            Fixture.Tag = this;
            AttachFixtureCallbacks();
            SyncCachedCollisionLayersToFixture();
            ReapplyFixtureMaterial();
            RememberInstalledShape(kind, vertices, offset, radius, size);
        }

        /// <summary>像素顶点 → Aether 物理米顶点（含整体偏移）。</summary>
        private static nkast.Aether.Physics2D.Common.Vertices ToAetherVertices(
            IReadOnlyList<Vector2> vertices, Vector2 offset)
        {
            var offM = offset.ToPhysics();
            var result = new nkast.Aether.Physics2D.Common.Vertices(vertices.Count);
            for (int i = 0; i < vertices.Count; i++)
            {
                var v = vertices[i].ToPhysics();
                result.Add(new nkast.Aether.Physics2D.Common.Vector2(v.X + offM.X, v.Y + offM.Y));
            }
            return result;
        }

        /// <summary>顶点表去退化（去相邻重复 / 过近点，物理侧对零长边敏感）。</summary>
        /// <param name="source">源顶点表（null 视为空表）。</param>
        /// <param name="dropClosingDuplicate">是否额外去掉"与首点重合的尾点"（闭环链专用：物理侧视其为零长边）。</param>
        private static List<Vector2> NormalizeVertices(IReadOnlyList<Vector2>? source, bool dropClosingDuplicate = false)
        {
            var result = new List<Vector2>();
            if (source == null) return result;
            for (int i = 0; i < source.Count; i++)
            {
                var p = source[i];
                if (result.Count > 0)
                {
                    var last = result[^1];
                    float dx = p.X - last.X, dy = p.Y - last.Y;
                    if (dx * dx + dy * dy <= 1e-6f) continue;
                }
                result.Add(p);
            }
            if (dropClosingDuplicate && result.Count >= 2)
            {
                var first = result[0];
                var last = result[^1];
                float dx = first.X - last.X, dy = first.Y - last.Y;
                if (dx * dx + dy * dy <= 1e-6f) result.RemoveAt(result.Count - 1);
            }
            return result;
        }

        private List<Vector2> NormalizePolygonVertices() => NormalizeVertices(PolygonVertices);

        /// <summary>闭环链顶点归一（额外丢弃闭合重复首点；其余同多边形）。</summary>
        private List<Vector2> NormalizeLoopVertices() => NormalizeVertices(LoopVertices, dropClosingDuplicate: true);

        /// <summary>顶点表逐点相等比较（null 语义：两者同为 null 才算相等）。</summary>
        private static bool VerticesEqual(List<Vector2>? a, List<Vector2>? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        private void RememberInstalledShape(ColliderShapeType kind, List<Vector2>? vertices,
            Vector2 offset, float radius, Vector2 size = default)
        {
            _installed = new InstalledShape
            {
                Kind = kind,
                Size = size,
                Radius = radius,
                Offset = offset,
                Vertices = vertices != null ? new List<Vector2>(vertices) : null,
            };
            _hasInstalled = true;
        }

        /// <summary>夹具重建后把"夹具级属性"重放到新夹具上（否则一律读到默认值）。</summary>
        private void ReapplyFixtureMaterial()
        {
            if (Fixture == null) return;
            Fixture.Restitution = _lastRestitution;
            Fixture.Friction = _lastFriction;
            Fixture.IsSensor = _lastIsSensor;
            SyncCachedCollisionLayersToFixture();   // 内部按"是否显式设置"守卫
        }

        /// <summary>重建 Body 时的状态快照（只含公开可写属性）。</summary>
        private struct BodyState
        {
            public BodyType BodyType;
            public AetherVector2 Position;
            public float Rotation;
            public AetherVector2 LinearVelocity;
            public float AngularVelocity;
            public float LinearDamping;
            public float AngularDamping;
            public bool IgnoreGravity;
            public bool FixedRotation;
            public bool Awake;
            public bool SleepingAllowed;
            public bool Enabled;
            public bool IsBullet;
        }

        private BodyState CaptureBodyState(Body body) => new BodyState
        {
            BodyType = body.BodyType,
            Position = body.Position,
            Rotation = body.Rotation,
            LinearVelocity = body.LinearVelocity,
            AngularVelocity = body.AngularVelocity,
            LinearDamping = body.LinearDamping,
            AngularDamping = body.AngularDamping,
            IgnoreGravity = body.IgnoreGravity,
            FixedRotation = body.FixedRotation,
            Awake = body.Awake,
            SleepingAllowed = body.SleepingAllowed,
            Enabled = body.Enabled,
            IsBullet = body.IsBullet,
        };

        private static void RestoreBodyState(Body body, in BodyState state)
        {
            body.BodyType = state.BodyType;
            body.Position = state.Position;
            body.Rotation = state.Rotation;
            body.LinearVelocity = state.LinearVelocity;
            body.AngularVelocity = state.AngularVelocity;
            body.LinearDamping = state.LinearDamping;
            body.AngularDamping = state.AngularDamping;
            body.IgnoreGravity = state.IgnoreGravity;
            body.FixedRotation = state.FixedRotation;
            body.SleepingAllowed = state.SleepingAllowed;
            body.Enabled = state.Enabled;
            body.IsBullet = state.IsBullet;
            body.Awake = state.Awake;
        }

        /// <summary>
        /// <b>换形状 = 重建整个 Body</b>（<b>不是</b>原地改夹具）。
        /// <para>
        /// ★ 原因：物理库<b>没有公开的"销毁单个夹具"API</b>（Fixture 只有事件/RayCast/TestPoint/Refilter；
        /// Body 只有 DestroyProxies/DestroyContacts）。手改内部 FixtureList 能编译，但会留下脏 broadphase proxy
        /// ⇒ 运行期"穿过看不见的墙"，且<b>编辑期看不出来</b>（不 Step）。因此走全公开 API：
        /// <c>World.Remove(old) → new Body() → 迁移状态 → World.Add(new) → 重建夹具</c>。
        /// </para>
        /// <para>代价：接触与关节会重置——编辑期改形状是一次性离散操作，可接受。</para>
        /// </summary>
        private void RebuildFixtureFromMirror()
        {
            var old = Body;
            var world = old?.World;
            if (old == null || world == null)
            {
                // 还没进物理世界：无需重建，等进世界后由 InitializePhysics 再收口一次
                Fixture = null;
                _hasInstalled = false;
                return;
            }

            DetachFixtureCallbacks();
            _currentContacts.Clear();
            var state = CaptureBodyState(old);

            try
            {
                world.Remove(old);
                var replacement = new Body();
                RestoreBodyState(replacement, state);
                Body = replacement;
                world.Add(replacement);

                Fixture = null;              // 新 Body 天然无夹具 ⇒ 不会撞 AddCollider 的抛异常分支
                _hasInstalled = false;
                SyncNodeToBody();            // 位置以节点 Transform 为真相源
                EnsureFixtureFromMirror();
            }
            catch (Exception ex)
            {
                DebugLog.Error($"[RigidBody2D] 夹具重建失败，已回滚到原刚体：{ex.GetType().Name}: {ex.Message}");
                if (Body != old)
                {
                    Body = old;
                    if (old.World == null && !world.BodyList.Contains(old)) world.Add(old);
                }
                Fixture = old.FixtureList.Count > 0 ? old.FixtureList[0] : null;
                _hasInstalled = false;
                AttachFixtureCallbacks();
            }
        }

        /// <summary>给唯一 Fixture 挂载碰撞事件回调。</summary>
        private void AttachFixtureCallbacks()
        {
            if (Fixture == null) return;
            // 先解绑（防止重复挂载导致多次触发）
            Fixture.OnCollision -= OnAetherCollision;
            Fixture.OnSeparation -= OnAetherSeparation;
            Fixture.OnCollision += OnAetherCollision;
            Fixture.OnSeparation += OnAetherSeparation;
        }

        /// <summary>解绑 Fixture 上的碰撞回调（在解绑物理世界/Dispose 时调用，防止内存泄漏）。</summary>
        private void DetachFixtureCallbacks()
        {
            if (Fixture == null) return;
            Fixture.OnCollision -= OnAetherCollision;
            Fixture.OnSeparation -= OnAetherSeparation;
        }

        // ==================== Aether 碰撞回调 ====================

        /// <summary>
        /// Aether Fixture.OnCollision 回调：两 Fixture 开始碰撞/持续碰撞时触发（Aether PreSolve 阶段，每帧调用）。
        /// 返回 false 表示忽略本次碰撞响应（两物体互相穿透）。
        /// </summary>
        private bool OnAetherCollision(Fixture sender, Fixture other, Contact contact)
        {
            var otherBody = other?.Tag as RigidBody2D;
            if (otherBody == null) return true; // 对端不是 RigidBody2D（无 Tag 或 Tag 类型不匹配），默认允许碰撞

            // 单边碰撞（one-way）：对端动态体正在向上穿越（Y-down 向上 = 速度 Y 为负）→ 禁用本帧接触。
            // OnCollision 每帧重评，速度转正（下落）/归零（站立）后接触自然恢复——从下方可穿、上方可站。
            // 在 Enter/Stay 分支之前短路：不记录接触、不触发事件（穿越期间对双方均无碰撞语义）。
            if (OneWay
                && otherBody.Body != null && otherBody.Body.BodyType == BodyType.Dynamic
                && otherBody.LinearVelocity.Y < -OneWayMinUpwardSpeed)
            {
                return false;
            }

            bool isNewContact = _currentContacts.Add(otherBody);
            if (!isNewContact)
            {
                // 已在接触集合中 → 持续接触阶段：触发 CollisionStay（每帧 PreSolve 都会进来）
                var stayArgs = BuildCollisionArgs(otherBody, contact);
                CollisionStay?.Invoke(this, stayArgs);

                bool ignoreStay = stayArgs.IgnoreCollision;

                // 对称地给对方也触发一次 Stay（避免对方因 OnCollision 调用顺序不同而漏触发）
                if (otherBody._currentContacts.Contains(this))
                {
                    var stayArgsForOther = BuildCollisionArgs(this, contact, flipNormal: true);
                    otherBody.CollisionStay?.Invoke(otherBody, stayArgsForOther);
                    ignoreStay |= stayArgsForOther.IgnoreCollision;
                }

                // Stay 阶段仍可跳过物理响应：双方任一回调设置 IgnoreCollision=true 即可。
                return !ignoreStay;
            }

            // 首次接触：构造事件参数并触发 CollisionEnter
            var args = BuildCollisionArgs(otherBody, contact);
            CollisionEnter?.Invoke(this, args);

            // 对称地也给对方触发一次（如果对方尚未记录本刚体为接触中），保证双方都收到 Enter
            if (!otherBody._currentContacts.Contains(this))
            {
                otherBody._currentContacts.Add(this);
                var argsForOther = BuildCollisionArgs(this, contact, flipNormal: true);
                otherBody.CollisionEnter?.Invoke(otherBody, argsForOther);
            }

            return !args.IgnoreCollision;
        }

        /// <summary>
        /// Aether Fixture.OnSeparation 回调：两 Fixture 彻底分离时触发一次。
        /// </summary>
        private void OnAetherSeparation(Fixture sender, Fixture other, Contact contact)
        {
            var otherBody = other?.Tag as RigidBody2D;
            if (otherBody == null) return;

            bool wasInContact = _currentContacts.Remove(otherBody);
            if (!wasInContact) return; // 没有记录过就不触发 Exit（防重复）

            var args = BuildCollisionArgs(otherBody, contact);
            CollisionExit?.Invoke(this, args);

            // 对称地给对方触发 Exit
            if (otherBody._currentContacts.Remove(this))
            {
                var argsForOther = BuildCollisionArgs(this, contact, flipNormal: true);
                otherBody.CollisionExit?.Invoke(otherBody, argsForOther);
            }
        }

        /// <summary>
        /// 从 Aether Contact 构造 Collision2DEventArgs，自动把米单位转换为像素单位。
        /// </summary>
        private Collision2DEventArgs BuildCollisionArgs(RigidBody2D other, Contact contact, bool flipNormal = false)
        {
            Vector2 normalPx = -Vector2.UnitY; // 默认值兜底（向上，对应从下方撞击）
            Vector2 pointPx = Vector2.Zero;
            float relNormalSpeed = 0f;

            try
            {
                // GetWorldManifold 返回世界坐标（米）+世界法线
                contact.GetWorldManifold(out var wNormal, out var wPoints);

                // 法线是单位方向向量，不能用 ToXna()（会乘 PixelsPerMeter 导致长度为 32），只做类型转换
                Vector2 n = wNormal.ToXnaDir();
                if (flipNormal) n = -n;
                // 归一化保险（数值误差可能导致长度偏离 1）
                if (n.LengthSquared() > 0.0001f) n.Normalize();
                normalPx = n;

                // 取第一个接触点（像素单位）
                Vector2 p0 = wPoints[0].ToXna();
                pointPx = p0;

                // 沿法线的接近速度（米/秒→像素/秒）：wNormal 是从 FixtureA 指向 FixtureB 的单位法线
                if (Body != null && other.Body != null)
                {
                    var velA = Body.LinearVelocity;
                    var velB = other.Body.LinearVelocity;
                    var relVel = velA - velB;
                    nkast.Aether.Physics2D.Common.Vector2.Dot(ref relVel, ref wNormal, out float velAlongNormalMps);
                    relNormalSpeed = velAlongNormalMps * PhysicsController.PixelsPerMeter;
                }
            }
            catch (Exception ex)
            {
                //在接触信息尚未就绪时可能抛异常（如传感器接触但未求解），兜底使用默认值
            }

            return new Collision2DEventArgs(this, other, contact, normalPx, pointPx, relNormalSpeed);
        }

        /// <summary>设置物理材质（弹性/摩擦）。等价于分别设置 Restitution / Friction。</summary>
        public RigidBody2D SetMaterial(float restitution, float friction)
        {
            Restitution = restitution;
            Friction = friction;
            return this;
        }

        // --- 便捷属性链式别名（保持原 API 风格）---

        /// <summary>链式设置 <see cref="FixedRotation"/>（是否固定旋转）。</summary>
        public RigidBody2D ModifyFixedRotation(bool value) { FixedRotation = value; return this; }

        /// <summary>链式设置 <see cref="Mass"/>（质量，千克）。</summary>
        public RigidBody2D ModifyMass(float mass) { Mass = mass; return this; }

        /// <summary>链式设置 <see cref="Rotation"/>（世界弧度）。</summary>
        public RigidBody2D ModifyRotation(float rotation) { Rotation = rotation; return this; }

        /// <summary>链式设置 <see cref="LinearVelocity"/>（像素/秒）。</summary>
        public RigidBody2D ModifyLinearVelocity(Vector2 vPxPerSec) { LinearVelocity = vPxPerSec; return this; }

        /// <summary>链式设置 <see cref="AngularVelocity"/>（弧度/秒）。</summary>
        public RigidBody2D ModifyAngularVelocity(float w) { AngularVelocity = w; return this; }

        /// <summary>链式设置 <see cref="LinearDamping"/>（线性阻尼）。</summary>
        public RigidBody2D ModifyLinearDamping(float d) { LinearDamping = d; return this; }

        /// <summary>链式设置 <see cref="AngularDamping"/>（角阻尼）。</summary>
        public RigidBody2D ModifyAngularDamping(float d) { AngularDamping = d; return this; }

        /// <summary>立即施加冲量（像素/秒）。内部自动换算到物理单位。</summary>
        public void ApplyLinearImpulse(Vector2 impulsePxPerSec, Vector2? worldPointPx = null)
        {
            if (!_isPhysicsInitialized || Body?.World == null) return;
            var j = impulsePxPerSec.ToPhysics();
            if (worldPointPx.HasValue)
            {
                var p = worldPointPx.Value.ToPhysics();
                Body.ApplyLinearImpulse(ref j, ref p);
            }
            else
            {
                Body.ApplyLinearImpulse(ref j);
            }
        }

        /// <summary>施加力（像素/秒²）。注意：力必须持续施加才有效。</summary>
        public void ApplyForce(Vector2 forcePxPerSec2)
        {
            if (!_isPhysicsInitialized || Body?.World == null) return;
            var f = forcePxPerSec2.ToPhysics();
            Body.ApplyForce(ref f);
        }

        /// <summary>获取当前线速度方向的单位向量（零速度时返回 <see cref="Vector2.Zero"/>）。</summary>
        /// <returns>线速度方向单位向量。</returns>
        public Vector2 GetLinearVelocityDirection()
        { 
            return LinearVelocity != Vector2.Zero ? Vector2.Normalize(LinearVelocity) : Vector2.Zero;
        }

        // ==================== Transform 同步（PhysicsController 内部调用）====================

        /// <summary>把挂载节点当前 Transform（世界位置+旋转 + LocalOffset）同步到物理 Body。
        /// PhysicsController 会在每次 Step 前对所有 BodyType 调用（用户改 Transform 即 teleport）。</summary>
        public void SyncNodeToBody()
        {
            if (_mountNode == null || Body == null)
            {
                return;
            }
            var posPx = _mountNode.Transform.GetWorldPosition2D();
            var rotRad = _mountNode.Transform.GetWorldRotation2D();
            Body.Position = posPx.ToPhysics() + Offset.ToPhysics();
            Body.Rotation = rotRad;
        }

        /// <summary>PhysicsController 在 Step() 之后对 Dynamic 调用：把物理位置写回 Node 局部 Transform。</summary>
        public void SyncBodyToNode()
        {
            if (_mountNode == null || Body == null)
            {
                return;
            }

            // 物理/渲染插值（opt-in）：写回前记录本固定步前的世界位姿，写回后登记「前→后」区间。
            // 默认关闭时不做任何额外矩阵读取/分解。
            bool captureInterpolation = StoneEngine.Components.RenderInterpolation.Enabled;
            Vector3 interpPrevPos = default;
            Quaternion interpPrevRot = default;
            if (captureInterpolation)
            {
                interpPrevPos = _mountNode.Transform.WorldPosition;
                interpPrevRot = _mountNode.Transform.WorldRotation;
            }

            // 1) 世界位置 → 局部位置
            var worldPosPx = Body.Position.ToXna() - Offset;
            var parent = _mountNode.Parent;

            // [RBDebug] 敌人位置突变监视：物理回写导致 Node 瞬移 >32px（一格）时打印现场
            if (_mountNode.Name == "Enemy")
            {
                var before = _mountNode.Transform.GetWorldPosition2D();
                var delta = worldPosPx - before;
                if (delta.LengthSquared() > 32f * 32f)
                {
                    Console.WriteLine($"[RBDebug] ⚠ 突变：Node {before} -> {worldPosPx}（Δ{delta}），Body=({Body.Position.X:F2},{Body.Position.Y:F2})phys，接触数={_currentContacts.Count}");
                }
            }

            if (parent == null || parent.Transform == null)
            {
                _mountNode.Transform.SetPosition2D(worldPosPx);
            }
            else
            {
                Matrix parentWorld = parent.Transform.GetWorldMatrix();
                Matrix invParent = Matrix.Invert(parentWorld);
                Vector3 localV3 = Vector3.Transform(new Vector3(worldPosPx.X, worldPosPx.Y, _mountNode.Transform.Position.Z), invParent);
                _mountNode.Transform.Position = localV3;
            }

            // 2) 世界旋转 → 局部旋转
            float worldRotRad = Body.Rotation;
            if (parent == null || parent.Transform == null)
            {
                _mountNode.Transform.SetRotation2D(worldRotRad);
            }
            else
            {
                float parentWorldRotRad = parent.Transform.GetWorldRotation2D();
                float localRotRad = worldRotRad - parentWorldRotRad;
                while (localRotRad > MathHelper.Pi)
                {
                    localRotRad -= MathHelper.TwoPi;
                }
                while (localRotRad < -MathHelper.Pi)
                {
                    localRotRad += MathHelper.TwoPi;
                }
                _mountNode.Transform.SetRotation2D(localRotRad);
            }

            if (captureInterpolation)
            {
                _mountNode.Transform.SetRenderInterpolationPose(
                    interpPrevPos, interpPrevRot,
                    _mountNode.Transform.WorldPosition, _mountNode.Transform.WorldRotation);
            }
        }

        // ==================== 碰撞体世界几何（触发器系统用；见 IColliderShape2D）====================

        /// <inheritdoc />
        public bool HasColliderShape => ColliderShape switch
        {
            ColliderShapeType.Box => Math.Abs(BoxSize.X) > 1e-4f && Math.Abs(BoxSize.Y) > 1e-4f,
            ColliderShapeType.Circle => Math.Abs(CircleRadius) > 1e-4f,
            ColliderShapeType.Polygon => PolygonVertices is { Count: >= 3 },
            ColliderShapeType.Loop => LoopVertices is { Count: >= 3 },
            _ => false,
        };

        /// <inheritdoc />
        public Vector2 GetWorldCenter()
        {
            if (_mountNode?.Transform == null) return Vector2.Zero;
            return _mountNode.Transform.GetWorldPosition2D() + Offset;
        }

        /// <inheritdoc />
        /// <remarks>
        /// 与物理 Body / 编辑器调试轮廓同一套世界变换：
        /// <c>Body 中心 = 节点世界位置 + Offset</c>，形状偏移/顶点是 Body 局部像素并随节点世界旋转；
        /// 物理<b>不应用</b>节点 Transform.Scale。
        /// </remarks>
        public bool TryGetWorldPolygon(out PolygonF polygon)
        {
            polygon = default;
            if (_mountNode?.Transform == null) return false;
            if (!HasColliderShape) return false;

            Vector2 center = _mountNode.Transform.GetWorldPosition2D() + Offset;
            float rotation = _mountNode.Transform.GetWorldRotation2D();
            Matrix rotationMatrix = Matrix.CreateRotationZ(rotation);
            Vector2 ToWorld(Vector2 bodyLocal) => center + Vector2.Transform(bodyLocal, rotationMatrix);

            Vector2[] points;
            switch (ColliderShape)
            {
                case ColliderShapeType.Box:
                {
                    var half = new Vector2(Math.Abs(BoxSize.X) * 0.5f, Math.Abs(BoxSize.Y) * 0.5f);
                    Vector2 o = BoxOffset;
                    points = new[]
                    {
                        ToWorld(o + new Vector2(-half.X, -half.Y)),
                        ToWorld(o + new Vector2(half.X, -half.Y)),
                        ToWorld(o + new Vector2(half.X, half.Y)),
                        ToWorld(o + new Vector2(-half.X, half.Y)),
                    };
                    break;
                }
                case ColliderShapeType.Circle:
                {
                    // 物理圆不受节点旋转影响（旋转对称），世界圆心 = Body 中心 + 旋转后的偏移。
                    Vector2 circleCenter = ToWorld(CircleOffset);
                    float radius = Math.Abs(CircleRadius);
                    const int segments = 20; // 与 Trigger 圆的默认近似精度对齐
                    points = new Vector2[segments];
                    for (int i = 0; i < segments; i++)
                    {
                        float a = (float)(i / (double)segments * Math.PI * 2.0);
                        points[i] = circleCenter + new Vector2((float)Math.Cos(a) * radius, (float)Math.Sin(a) * radius);
                    }
                    break;
                }
                case ColliderShapeType.Loop:
                case ColliderShapeType.Polygon:
                {
                    bool loop = ColliderShape == ColliderShapeType.Loop;
                    IReadOnlyList<Vector2>? vertices = loop ? LoopVertices : PolygonVertices;
                    Vector2 o = loop ? LoopOffset : PolygonOffset;
                    if (vertices == null || vertices.Count < 3) return false;
                    points = new Vector2[vertices.Count];
                    for (int i = 0; i < vertices.Count; i++)
                        points[i] = ToWorld(vertices[i] + o);
                    break;
                }
                default:
                    return false;
            }

            try
            {
                polygon = new PolygonF(points);
                return true;
            }
            catch
            {
                // 退化几何（相邻顶点重合/共线）不应让触发器系统抛异常。
                return false;
            }
        }

        // ==================== 便捷接触查询 ====================

        /// <summary>
        /// 检查当前是否与指定刚体正在接触中。
        /// 常见用途：rb.IsTouching(groundRb) → "是否站在地上"。
        /// </summary>
        public bool IsTouching(RigidBody2D other)
        {
            if (other == null)
            {
                return false;
            }
            return _currentContacts.Contains(other);
        }

        /// <summary>
        /// 检查当前是否正在与任何物体接触。
        /// </summary>
        public bool IsTouchingAny() => _currentContacts.Count > 0;

        /// <summary>
        /// 检查当前是否与满足条件的刚体接触（传入谓词自定义匹配规则）。
        /// 例：rb.IsTouching(r => r.MountNode?.Name.StartsWith("Enemy") == true) → 是否接触到敌人。
        /// </summary>
        public bool IsTouching(Predicate<RigidBody2D> predicate)
        {
            if (predicate == null)
            {
                return false;
            }
            foreach (var c in _currentContacts)
            {
                if (predicate(c))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>便捷链式别名：将 Fixture 设为传感器（仅触发事件不阻挡）。</summary>
        public RigidBody2D AsSensor() { IsSensor = true; return this; }

        /// <summary>便捷链式别名：将 Fixture 设为实体碰撞（关闭传感器模式）。</summary>
        public RigidBody2D AsSolid() { IsSensor = false; return this; }

        /// <summary>
        /// 启用单边碰撞（one-way）：动态体从下方上穿放行、从上方落下被支撑。
        /// 典型用于平台跳跃的单向薄板瓦片。详见 <see cref="OneWay"/>。
        /// </summary>
        /// <param name="minUpwardSpeed">穿越判定阈值（像素/秒），需大于静止抖动、小于跳跃上升速度。</param>
        public RigidBody2D WithOneWay(float minUpwardSpeed = 1f)
        {
            OneWay = true;
            OneWayMinUpwardSpeed = minUpwardSpeed;
            return this;
        }

        // ==================== 对象池支持（IPoolable） ====================

        /// <inheritdoc />
        public bool IsInUse { get; set; }

        /// <summary>
        /// 当挂载 RigidBody2D 的节点从对象池被重新借出时调用。
        /// 关键约定：<b>不清理 _pendingOps</b>。
        /// 原因：预热实例在工厂创建时（还没进入 Scene / World）WithBox/SetCollisionLayers
        /// 等链式 API 会通过 SafeExecute 把"创建 Fixture + 写碰撞层"塞进 _pendingOps，
        /// 这些动作必须在 InitializePhysics（OnEnable → BindToScenePhysics → InitializePhysics）
        /// 里执行完才能让 Fixture 真实存在。如果这里误清空，则刚体无形状 → 永远不参与碰撞。
        /// </summary>
        public void OnRentedFromPool()
        {
            // 不清 _pendingOps：保留预热/工厂或上次归还前未完成的队列，
            // 让 BindToScenePhysics → InitializePhysics 有机会补齐 Fixture 与碰撞层。
            _currentContacts.Clear();

            // 如果 Body 已在 World 中（OnEnable 会先注册），立即把物理量重置，
            // 防止携带归还前的线/角速度飞到不期望位置。
            if (Body != null)
            {
                Body.LinearVelocity = AetherVector2.Zero;
                Body.AngularVelocity = 0f;
                // Reset 需要 Awake 才能在下一帧正确参与求解（若 Body 被自动休眠则重置无效）
                Body.Awake = true;
            }
        }

        /// <summary>
        /// 当挂载 RigidBody2D 的节点归还到对象池时调用：
        /// ① 保证 Body 从物理世界彻底移除（兜底再调一次解绑，避免父链已断导致反射 Enabled=false → OnDisable 路径失效）；
        /// ② 清空触点 / 解绑 Fixture 事件 / 速度归零，降低回池期间的引用。
        /// 
        /// 注意：这里也<b>不主动清 _pendingOps</b>，因为对象池预热出来的实例从未进入过
        /// World，其 Fixture 创建仍在队列里等待首次 Rent。若在这里清空，则首次借也会丢失 Fixture。
        /// </summary>
        public void OnReturnedToPool()
        {
            // 兜底解绑：即使 Node 之前执行顺序把 OwnerScene 弄丢、或者 Enabled 因为值没变没触发 OnDisable，
            // 这里也一定把 Body 从 World 中移除。TryUnregisterFromScenePhysics 内部是幂等的（_binding 置空后第二次无副作用）。
            TryUnregisterFromScenePhysics();

            _currentContacts.Clear();
            // 不要清 _pendingOps：
            //   - 预热实例：Fixture 还没建，队列里的 WithBox/SetCollisionLayers 必须等到 Rent 时 InitializePhysics 补跑
            //   - 已初始化实例：归还时 Fixture 已经存在，即使清空队列也无意义，留着也不影响
            DetachFixtureCallbacks();
            if (Body != null)
            {
                Body.LinearVelocity = AetherVector2.Zero;
                Body.AngularVelocity = 0f;
            }
        }
    }

    // ==================== 碰撞事件参数 ====================

    /// <summary>
    /// 2D 碰撞事件参数（像素单位，方便直接用于游戏逻辑）。
    /// </summary>
    public sealed class Collision2DEventArgs : EventArgs
    {
        /// <summary>收到碰撞事件的刚体（回调的 this）。</summary>
        public RigidBody2D Self { get; }

        /// <summary>与之碰撞的对方刚体。</summary>
        public RigidBody2D Other { get; }

        /// <summary>
        /// Aether 原始 Contact 对象（高级用法：用于修改接触属性、获取 Manifold 等）。
        /// 注意：坐标/速度单位为 Aether 物理米，不是像素。
        /// </summary>
        public Contact Contact { get; }

        /// <summary>
        /// 碰撞法线（世界坐标，单位向量，单位为像素坐标空间）。
        /// 方向：从 Other 指向 Self（即 Self 被 Other 撞击的方向，或 Self 受到冲量的方向）。
        /// 举例：球落到地板上时，球收到的 Normal 为 (0, -1)（向上，被地板顶住）。
        /// </summary>
        public Vector2 Normal { get; }

        /// <summary>
        /// 第一个接触点的世界坐标（像素）。
        /// </summary>
        public Vector2 WorldPoint { get; }

        /// <summary>
        /// 碰撞瞬间沿法线方向的相对速度（像素/秒）。
        /// 负值表示两物体正在互相接近（有碰撞冲击）；绝对值越大撞击越剧烈；
        /// 正值表示正在分离（此值主要在 Stay 阶段有意义）。
        /// 可用于基于速度阈值判断是否播放撞击音效、生成粒子、扣血等。
        /// </summary>
        public float RelativeNormalSpeed { get; }

        /// <summary>
        /// 仅在 CollisionEnter 回调中有效。
        /// 设置为 true 表示忽略本次碰撞响应（两物体将互相穿透，不产生物理反弹/摩擦）。
        /// 常用于实现"无敌帧穿透"、"只检测不阻挡"的触发器等效果。
        /// 注意：此设置只对首次接触的碰撞有效，持续接触中的每帧是否忽略需后续添加 Stay 事件或使用
        /// Fixture.IsSensor / CollisionFilter 来实现。
        /// </summary>
        public bool IgnoreCollision { get; set; }

        /// <summary>构造碰撞事件参数。</summary>
        /// <param name="self">收到事件的刚体。</param>
        /// <param name="other">对方刚体。</param>
        /// <param name="contact">Aether 原始接触对象（米单位）。</param>
        /// <param name="normal">碰撞法线（像素坐标空间单位向量，从 Other 指向 Self）。</param>
        /// <param name="worldPoint">首个接触点世界坐标（像素）。</param>
        /// <param name="relativeNormalSpeed">沿法线相对速度（像素/秒，负=接近）。</param>
        public Collision2DEventArgs(RigidBody2D self, RigidBody2D other, Contact contact, Vector2 normal, Vector2 worldPoint, float relativeNormalSpeed)
        {
            Self = self;
            Other = other;
            Contact = contact;
            Normal = normal;
            WorldPoint = worldPoint;
            RelativeNormalSpeed = relativeNormalSpeed;
        }

        /// <summary>格式化为可读字符串（调试用）。</summary>
        public override string ToString()
        { 
            return $"Collision: {Self?.MountNode?.Name} <-> {Other?.MountNode?.Name}, normal={Normal}, point={WorldPoint}, relSpeed={RelativeNormalSpeed:F1}";
        }
    }
}
