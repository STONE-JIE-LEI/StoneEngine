using Microsoft.Xna.Framework;
using AetherMath = nkast.Aether.Physics2D.Common;
using nkast.Aether.Physics2D.Dynamics;
using nkast.Aether.Physics2D.Dynamics.Contacts;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;

namespace StoneEngine.Physics
{
    /// <summary>
    /// 全局物理调度器：注册到 EngineGame.Components 即可启用整个物理模块。
    /// - 不使用物理：不添加此组件 → 零开销；
    /// - 使用物理：new PhysicsController(game) 注册到 Components → 自动监听 SceneManager 场景切换，
    ///   为每个激活场景独立创建/销毁 World；RigidBody2D 组件在 Mount/OnEnable 时自动注册。
    ///
    /// 固定步更新顺序（EngineGame.FixedTick 调度）：
    ///   1) 场景里各 Component/Script 的 FixedUpdate（施加力、改 Kinematic Transform…）
    ///   2) PhysicsController.FixedUpdate：
    ///        a) Kinematic/Static Body：Node.Transform 有变化则 Node→Body
    ///        b) world.Step(FixedTimeStep) 积分
    ///        c) Dynamic Body：物理 Body → Node.Transform（Single Source of Truth）
    /// </summary>
    public sealed class PhysicsController : IGameComponent, IFixedUpdateableSettings, IFixedUpdateDriver, IDisposable
    {
        // ---------- 常量 ----------

        /// <summary>默认像素/米换算比例（32 像素 = 1 物理米）。</summary>
        public const float DefaultPixelsPerMeter = 32f;

        /// <summary>全局像素/米换算比例，可在游戏启动时修改（影响所有换算与重力）。</summary>
        public static float PixelsPerMeter = DefaultPixelsPerMeter;

        /// <summary>米→像素换算系数（<c>1 / PixelsPerMeter</c>）。</summary>
        public static float MetersPerPixel => 1f / PixelsPerMeter;

        // ---------- 单例/全局索引 ----------
        private static readonly Dictionary<Scene, ScenePhysicsBinding> _bindings = new();
        private static PhysicsController _instance;

        /// <summary>全局唯一实例（构造函数创建后即赋值，Dispose 时清空）。</summary>
        public static PhysicsController Instance => _instance;

        // ---------- 成员 ----------
        private readonly EngineGame _game;
        private Scene _previousScene;

        private XnaVector2 _gravity = new(0f, 9.8f * PixelsPerMeter); // 像素单位：9.8 m/s² 换算到像素

        /// <summary>
        /// 世界重力（像素单位，每秒²；默认 9.8 m/s² 换算为像素）。
        /// 运行期 setter 会同步更新所有当前场景的 Aether World。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "重力（像素/秒²）", Order = 10)]
        public XnaVector2 Gravity
        {
            get => _gravity;
            set
            {
                _gravity = value;
                foreach (var binding in _bindings.Values)
                {
                    try { binding.SetGravity(value); } catch { /* 场景正在销毁时忽略 */ }
                }
            }
        }

        /// <summary>
        /// 像素/米换算比例的实例视图（转发静态 <see cref="PixelsPerMeter"/>）。
        /// 修改后需要重新进入预览/运行，既有刚体不会自动重新缩放。
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "像素/米", Order = 20, Min = 1, Max = 1024, Step = 1)]
        public float PixelsPerMeterValue
        {
            get => PixelsPerMeter;
            set => PixelsPerMeter = Math.Clamp(value, 1f, 1024f);
        }

        /// <summary>世界重力的米单位读写视图（与 <see cref="Gravity"/> 互为换算）。</summary>
        public AetherMath.Vector2 GravityMeters
        {
            get => Gravity.ToPhysics();
            set => Gravity = value.ToXna();
        }

        /// <summary>是否启用物理模拟（false 时 FixedUpdate 直接返回）。场景装配可设置。</summary>
        [SceneProperty(Category = "Physics", Label = "启用物理", Order = 0)]
        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                if (_enabled) RebindCurrentScene();   // 重新注册当前场景内的刚体（启用时补一次扫描）
                EnabledChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        private bool _enabled = true;

        /// <summary>
        /// 帧间渲染插值（opt-in，默认 <c>false</c>）：开启后动态刚体在固定步之间按剩余时间比例平滑绘制，
        /// 高刷新率显示器（120/144Hz）或渲染帧率与 60Hz 物理不同步时不再出现台阶式抖动。
        /// <para>
        /// 仅影响 <c>RenderManager.Draw</c> 期间读取到的世界矩阵；逻辑 Update/FixedUpdate/脚本/编辑器 Gizmo
        /// 读到的始终是真实 Transform（零逻辑变化）。关闭时零开销。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Physics", Label = "渲染插值（帧间平滑）", Order = 35)]
        public bool InterpolationEnabled
        {
            get => StoneEngine.Components.RenderInterpolation.Enabled;
            set => StoneEngine.Components.RenderInterpolation.Enabled = value;
        }

        /// <summary>更新顺序；默认 <c>int.MaxValue / 2</c>（建议放在 SceneManager 之后）。</summary>
        [SceneProperty(Category = "Physics", Label = "更新顺序", Order = 30)]
        public int UpdateOrder { get; set; } = int.MaxValue / 2; // 建议放在 SceneManager 之后

        /// <summary><see cref="Enabled"/> 变化时触发。</summary>
        public event EventHandler<EventArgs> EnabledChanged;

        /// <summary><see cref="UpdateOrder"/> 变化时触发。</summary>
        public event EventHandler<EventArgs> UpdateOrderChanged;

        /// <summary>
        /// 创建全局物理控制器。注意：构造函数不会自动注册到 <c>game.Components</c>，
        /// 需用户显式 <c>game.Components.Add(this)</c>，以便自行控制 UpdateOrder 与注册时机。
        /// 全进程仅允许一个实例。
        /// </summary>
        /// <param name="game">引擎宿主。</param>
        /// <exception cref="InvalidOperationException">已有实例存在时抛出（单例约束）。</exception>
        public PhysicsController(EngineGame game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            if (_instance != null)
            {
                throw new InvalidOperationException("PhysicsController 只能被实例化一次。请移除重复添加。");
            }
            _instance = this;
            // 注意：构造函数不自动 Add 到 game.Components，需用户显式 Components.Add(this)
            // 这样用户可控制 UpdateOrder 与注册时机，与其他 IGameComponent 保持一致。
        }

        // ==================== IGameComponent/初始化 ====================
        private bool _isInitialized;

        /// <summary>IGameComponent 初始化入口（由游戏组件系统调用；内部为懒初始化）。</summary>
        public void Initialize()
        {
            EnsureInitialized();
        }

        /// <summary>懒初始化：兼容 Components.Add 在 base.Initialize 之后才调用（此时 MG 不会再自动调 IGameComponent.Initialize）。</summary>
        private void EnsureInitialized()
        {
            if (_isInitialized) return;
            _isInitialized = true;
            // 抓取 SceneManager（EngineGame 里一定有）
            // 不缓存 SceneManager 实例：宿主可能在运行会话期间切换活跃栈，
            // 缓存会让播放结束后仍驱动旧栈（订阅静默失效）。统一经 game.Scenes 动态取。
            if (_game.Scenes == null)
            {
                throw new InvalidOperationException("找不到 SceneManager，请确认 EngineGame 已经初始化 SceneManager。");
            }
            // 场景切换事件：ActiveScene 变化时新建/销毁 World
            _game.SceneStackChanged += OnSceneChanged;
            // 若已经有 Active Scene（初始化在 SwitchTo 之后才调），立即绑定
            if (_game.Scenes.Current != null)
            {
                BindScene(_game.Scenes.Current);
                ScanAndRegisterSceneNodes(_game.Scenes.Current);
                _previousScene = _game.Scenes.Current;
            }
        }

        private void OnSceneChanged(object sender, EventArgs e)
        {
            var newScene = _game.Scenes.Current;
            // 旧场景：销毁绑定
            if (_previousScene != null && _previousScene != newScene) UnbindScene(_previousScene);
            // 新场景：创建绑定 + 扫描已存在的 RigidBody2D 组件
            if (newScene != null && newScene != _previousScene)
            {
                BindScene(newScene);
                ScanAndRegisterSceneNodes(newScene);
            }
            _previousScene = newScene;
        }

        // ==================== 对外：取场景绑定、注册/注销 ====================

        /// <summary>获取指定 Scene 对应的物理绑定（不存在则返回 null 或按需创建）。</summary>
        public static ScenePhysicsBinding ForScene(Scene scene, bool createIfMissing)
        {
            if (scene == null) return null;
            if (_bindings.TryGetValue(scene, out var binding)) return binding;
            if (!createIfMissing) return null;
            if (_instance == null) return null; // 没启用物理
            _instance.EnsureInitialized();
            _instance.BindScene(scene);
            _instance.ScanAndRegisterSceneNodes(scene);
            return _bindings[scene];
        }

        /// <summary>手动注册一个 RigidBody2D。推荐在 RigidBody2D.Mount 时自动调用，通常不必手动调用。</summary>
        public void Register(RigidBody2D rb)
        {
            EnsureInitialized();
            if (rb?.MountNode?.OwnerScene == null) return;
            var binding = ForScene(rb.MountNode.OwnerScene, createIfMissing: true);
            if (binding == null) return;
            if (binding.TrackedBodies.Add(rb))
            {
                // 注意：Body.World 是只读的，必须先 Add 进 World，Body.World 才会被设置
                if (rb.Body != null && !binding.World.BodyList.Contains(rb.Body))
                    binding.World.Add(rb.Body);
                // Add 成功后绑定到 Scene 并初始化（会执行 pending 操作）
                rb.BindToScenePhysics(binding);
                // 初次注册时同步 Node 初始 Transform（需要在 Body.World 已经设置后）
                rb.SyncNodeToBody();
                if (rb.MountNode?.Name == "Enemy")
                    Console.WriteLine($"[RBDebug] Register: node={rb.MountNode.Transform.GetWorldPosition2D()} -> body=({rb.Body.Position.X:F2},{rb.Body.Position.Y:F2})phys，World 刚体总数={binding.World.BodyList.Count}");
            }
            else if (rb.MountNode?.Name == "Enemy")
            {
                Console.WriteLine($"[RBDebug] Register: 敌人已在 TrackedBodies 中（重复注册被跳过），body=({rb.Body.Position.X:F2},{rb.Body.Position.Y:F2})phys");
            }
        }

        /// <summary>手动注销一个 RigidBody2D。推荐在 RigidBody2D.OnDisable/Dispose 时自动调用，通常不必手动调用。</summary>
        public void Unregister(RigidBody2D rb)
        {
            if (rb == null) return;
            ScenePhysicsBinding binding = null;
            if (rb.MountNode?.OwnerScene != null) _bindings.TryGetValue(rb.MountNode.OwnerScene, out binding);
            if (binding == null) return;
            if (binding.TrackedBodies.Remove(rb))
            {
                rb.UnbindFromScenePhysics();
            }
        }

        private void BindScene(Scene scene)
        {
            if (scene == null || _bindings.ContainsKey(scene)) return;
            _bindings.Add(scene, new ScenePhysicsBinding(this, scene, Gravity));
        }

        private void UnbindScene(Scene scene)
        {
            if (scene == null || !_bindings.TryGetValue(scene, out var binding)) return;
            _bindings.Remove(scene);
            binding.Dispose();
        }

        /// <summary>激活新场景时，遍历场景中已挂载的 RigidBody2D 并注册（应对"先 AddNode 后初始化 PhysicsController"的时序）。</summary>
        private void ScanAndRegisterSceneNodes(Scene scene)
        {
            if (scene == null) return;
            void Visit(Node node)
            {
                foreach (var comp in node.Components)
                {
                    if (comp is RigidBody2D rb && rb.Enabled) Register(rb);
                }
                foreach (var child in node.Children) Visit(child);
            }
            foreach (var root in scene.Nodes.GetNodes()) Visit(root);
        }

        /// <summary>启用物理时补一次当前场景绑定与刚体注册（编辑器装配完成后切 Enabled 生效）。</summary>
        private void RebindCurrentScene()
        {
            var scene = _game.Scenes.Current;
            if (scene == null) return;
            BindScene(scene);
            ScanAndRegisterSceneNodes(scene);
        }

        // ==================== IFixedUpdateableSettings, IFixedUpdateDriver：物理主循环 ====================

        void IFixedUpdateDriver.FixedUpdate(GameTime gameTime)
        {
            if (!Enabled) return;
            EnsureInitialized();

            // EngineGame.FixedTick 里 SceneManager.FixedUpdate 先于 PhysicsController.FixedUpdate
            // （SceneManager.UpdateOrder 默认为 0，PhysicsController 为 int.MaxValue/2）
            if (_game.Scenes.Current is Scene active && _bindings.TryGetValue(active, out var binding))
            {
                // 场景已冻结（如暂停菜单打开调用 Scene.Freeze）时跳过物理步进，
                // 否则活动场景被冻结但物理仍会积分，导致“暂停时物体继续下落/移动”。
                if (active.IsFreeze) return;
                StepScene(binding, gameTime.GetDeltaTime() * active.TimeScale); //物理模拟步进时间受场景缩放影响
            }
        }

        private void StepScene(ScenePhysicsBinding binding, float dt)
        {
            var world = binding.World;
            AetherMath.Vector2 gravity = world.Gravity; // m/s²
            float sceneScale = binding.Scene.TimeScale;

            // 收集需要处理的刚体
            var freeFlightBodies = new List<FreeFlightBodyState>();
            var pausedBodies = new List<PausedBodyState>();

            // 1) SyncNodeToBody + 预处理
            foreach (var rb in binding.TrackedBodies)
            {
                if (!rb.Enabled) continue;
                if (rb.MountNode == null) continue;
                if (rb.Body == null) continue;

                rb.SyncNodeToBody();

                if (rb.BodyType != BodyType.Dynamic) continue;

                float nodeEffective = rb.MountNode.GetEffectiveTimeScale();
                float factor;
                if (sceneScale <= 0f) factor = 0f;
                else factor = Math.Max(0f, nodeEffective / sceneScale);

                var body = rb.Body;

                if (factor == 0f)
                {
                    // 冻结：切 Kinematic，Step 后完整恢复
                    pausedBodies.Add(new PausedBodyState(
                        rb, body.Position, body.Rotation,
                        body.LinearVelocity, body.AngularVelocity, body.Awake));
                    body.BodyType = BodyType.Kinematic;
                    body.LinearVelocity = AetherMath.Vector2.Zero;
                    body.AngularVelocity = 0f;
                    body.Awake = false;
                    continue;
                }

                if (Math.Abs(factor - 1f) <= 0.001f) continue; // 1x 不需要处理

                // 检测是否在接触中：遍历 ContactList 找任意 IsTouching 的接触
                bool inContact = HasTouchingContact(body);

                if (inContact)
                {
                    // 接触/碰撞帧：不做任何修改，让 1x 物理自然处理
                    // → 接触求解器在正常速度/重力下工作，不会产生异常反弹
                    // → 接触是瞬态的（通常 1-2 帧），时间误差极小，后续帧自然修正
                    continue;
                }

                // 自由飞行（无接触）：预加重/减重力冲量使本帧净重力 = factor*g*dt
                var prePos = body.Position;
                var preRot = body.Rotation;
                var preLinVel = body.LinearVelocity;
                var preAngVel = body.AngularVelocity;

                AetherMath.Vector2 gravityAdj = new AetherMath.Vector2(
                    gravity.X * (factor - 1f) * dt,
                    gravity.Y * (factor - 1f) * dt);
                body.LinearVelocity = new AetherMath.Vector2(
                    preLinVel.X + gravityAdj.X,
                    preLinVel.Y + gravityAdj.Y);

                freeFlightBodies.Add(new FreeFlightBodyState(rb, factor, prePos, preRot, preLinVel, preAngVel));
            }

            // 2) 物理积分
            world.Step(dt);

            // 3) 恢复冻结体
            foreach (var state in pausedBodies)
            {
                var body = state.Rb.Body;
                if (body == null) continue;
                body.BodyType = BodyType.Dynamic;
                body.Position = state.PrePosition;
                body.Rotation = state.PreRotation;
                body.LinearVelocity = state.PreLinVel;
                body.AngularVelocity = state.PreAngVel;
                body.Awake = state.Awake;
            }

            // 4) 自由飞行体：位置矫正 + 速度矫正
            //    v_post(World.Step) = v_enter + g*dt = (v_pre + (factor-1)*g*dt) + g*dt = v_pre + factor*g*dt ✓
            //    x_post = x_pre + v_post*dt = x_pre + v_pre*dt + factor*g*dt²
            //    期望（semi-implicit factor*dt）：x' = x_pre + factor*v_pre*dt + factor²*g*dt²
            //    缺失位移：Δx_missing = (factor-1)*v_pre*dt + factor*(factor-1)*g*dt²
            //    速度保持 v_post = v_pre + factor*g*dt 不变（已是正确值），
            //    这样下一帧接触检测前的初速度就是正确的，不会像前几版那样放大碰撞冲量。
            foreach (var state in freeFlightBodies)
            {
                var body = state.Rb.Body;
                if (body == null) continue;
                float factor = state.Factor;

                AetherMath.Vector2 postPos = body.Position;
                float postRot = body.Rotation;

                AetherMath.Vector2 missingPos = new AetherMath.Vector2(
                    (factor - 1f) * state.PreLinVel.X * dt
                    + factor * (factor - 1f) * gravity.X * dt * dt,
                    (factor - 1f) * state.PreLinVel.Y * dt
                    + factor * (factor - 1f) * gravity.Y * dt * dt);
                float missingRot = (factor - 1f) * state.PreAngVel * dt;

                body.Position = new AetherMath.Vector2(
                    postPos.X + missingPos.X,
                    postPos.Y + missingPos.Y);
                body.Rotation = postRot + missingRot;

                // 速度不修改：v_post = v_pre + factor*g*dt（自由落体精确正确）
                // 角速度同理：保持物理引擎给出的值（碰撞帧不会进入此列表）
            }

            // 5) Dynamic 写回 Transform
            foreach (var rb in binding.TrackedBodies)
            {
                if (!rb.Enabled) continue;
                if (rb.BodyType == BodyType.Dynamic)
                {
                    rb.SyncBodyToNode();
                }
            }
        }

        /// <summary>检测 Body 是否有任何正在接触（IsTouching）的接触点。</summary>
        private static bool HasTouchingContact(Body body)
        {
            if (body == null) return false;
            ContactEdge edge = body.ContactList;
            while (edge != null)
            {
                if (edge.Contact != null && edge.Contact.IsTouching)
                    return true;
                edge = edge.Next;
            }
            return false;
        }

        /// <summary>时间冻结（factor=0）刚体的 Step 前快照。</summary>
        private readonly struct PausedBodyState
        {
            public readonly RigidBody2D Rb;

            public readonly AetherMath.Vector2 PrePosition;

            public readonly float PreRotation;

            public readonly AetherMath.Vector2 PreLinVel;

            public readonly float PreAngVel;

            public readonly bool Awake;

            public Body Body => Rb.Body;

            public PausedBodyState(RigidBody2D rb, AetherMath.Vector2 prePos, float preRot,
                AetherMath.Vector2 preLinVel, float preAngVel, bool awake)
            {
                Rb = rb; PrePosition = prePos; PreRotation = preRot;
                PreLinVel = preLinVel; PreAngVel = preAngVel; Awake = awake;
            }
        }

        /// <summary>自由飞行（无接触，factor≠1）刚体的 Step 前快照。</summary>
        private readonly struct FreeFlightBodyState
        {
            public readonly RigidBody2D Rb;

            public readonly float Factor;

            public readonly AetherMath.Vector2 PrePosition;

            public readonly float PreRotation;

            public readonly AetherMath.Vector2 PreLinVel;

            public readonly float PreAngVel;

            public Body Body => Rb.Body;

            public FreeFlightBodyState(RigidBody2D rb, float factor, AetherMath.Vector2 prePos, float preRot, AetherMath.Vector2 preLinVel, float preAngVel)
            {
                Rb = rb; Factor = factor;
                PrePosition = prePos; PreRotation = preRot;
                PreLinVel = preLinVel; PreAngVel = preAngVel;
            }
        }

        // ==================== 世界查询 API（Raycast / Overlap / PointTest）====================
        // 所有 API 均使用【像素单位】，内部自动换算为物理米。
        // 设计原则：
        //   - 返回 RigidBody2D（而不是 Aether Fixture/Body），便于用户直接操作节点/组件；
        //   - 提供 Scene 维度的静态便捷入口（对 CurrentScene 操作）与实例方法；
        //   - 支持 CollisionCategory 碰撞层过滤 + 自定义 Predicate 二次过滤。

        /// <summary>
        /// 射线检测命中结果（像素单位）。
        /// </summary>
        public sealed class RaycastHit2D
        {
            /// <summary>命中的刚体。</summary>
            public RigidBody2D RigidBody { get; }
            /// <summary>射线与碰撞体交点的世界坐标（像素）。</summary>
            public XnaVector2 WorldPoint { get; }
            /// <summary>命中位置的表面法线（单位向量，像素坐标空间）。</summary>
            public XnaVector2 Normal { get; }
            /// <summary>命中点在射线上的归一化距离（0=起点，1=终点）。</summary>
            public float Fraction { get; }
            /// <summary>从射线起点到命中点的实际距离（像素）。</summary>
            public float Distance { get; }

            public RaycastHit2D(RigidBody2D rb, XnaVector2 point, XnaVector2 normal, float fraction, float distance)
            {
                RigidBody = rb; WorldPoint = point; Normal = normal; Fraction = fraction; Distance = distance;
            }
        }

        // ---------- 静态便捷入口（对 SceneManager.Current 场景操作）----------

        /// <summary>
        /// 射线检测（最近命中）：从 origin 沿 direction 发射长度 maxDistance 的射线，返回第一个命中的刚体。
        /// 未命中返回 null。
        /// </summary>
        /// <param name="originPx">起点（像素，世界坐标）。</param>
        /// <param name="direction">方向向量（会被内部归一化，可传未归一化的方向）。</param>
        /// <param name="maxDistancePx">最大检测距离（像素）。默认无限远。</param>
        /// <param name="categoryMask">只命中匹配这些碰撞层的 Fixture。默认 All=所有层。</param>
        /// <param name="filter">可选：命中后再做业务层过滤（返回 false=跳过此命中）。例如跳过触发器、跳过自己等。</param>
        public static RaycastHit2D? Raycast(XnaVector2 originPx, XnaVector2 direction, float maxDistancePx = float.MaxValue, CollisionCategory categoryMask = CollisionCategory.All, Predicate<RigidBody2D>? filter = null)
        {
            var binding = GetActiveBindingOrNull();
            return binding == null ? null : RaycastInternal(binding, originPx, direction, maxDistancePx, categoryMask, filter, allHits: false)?[0];
        }

        /// <summary>
        /// 射线检测（全部命中）：按命中距离从近到远排序返回。未命中返回空数组（非 null）。
        /// 参数含义与 <see cref="Raycast"/> 一致。
        /// </summary>
        public static RaycastHit2D[] RaycastAll(XnaVector2 originPx, XnaVector2 direction, float maxDistancePx = float.MaxValue, CollisionCategory categoryMask = CollisionCategory.All, Predicate<RigidBody2D>? filter = null)
        {
            var binding = GetActiveBindingOrNull();
            if (binding == null) return Array.Empty<RaycastHit2D>();
            var list = RaycastInternal(binding, originPx, direction, maxDistancePx, categoryMask, filter, allHits: true);
            return list == null ? Array.Empty<RaycastHit2D>() : list.ToArray();
        }

        /// <summary>
        /// 点重叠检测：返回所有碰撞体内包含该点的刚体（即点落在形状内）。
        /// 常用于"鼠标点击拾取物体"、"检查出生点是否被占用"。
        /// </summary>
        public static RigidBody2D[] OverlapPoint(XnaVector2 pointPx, CollisionCategory categoryMask = CollisionCategory.All, Predicate<RigidBody2D>? filter = null)
        {
            var binding = GetActiveBindingOrNull();
            if (binding == null) return Array.Empty<RigidBody2D>();
            var results = new List<RigidBody2D>();
            var pM = pointPx.ToPhysics();
            foreach (var body in binding.World.BodyList)
            {
                foreach (var fix in body.FixtureList)
                {
                    if (fix == null) continue;
                    if (!CollidesWithCategory(fix, categoryMask)) continue;
                    if (!fix.TestPoint(ref pM)) continue;
                    if (!(fix.Tag is RigidBody2D rb)) continue;
                    if (filter != null && !filter(rb)) continue;
                    results.Add(rb);
                }
            }
            return results.ToArray();
        }

        /// <summary>
        /// 矩形重叠检测：返回所有与 AABB(centerPx,sizePx) 相交的刚体。
        /// 常用于"范围伤害"、"AOE 技能命中检测"、"区域内所有敌人检索"。
        /// </summary>
        public static RigidBody2D[] OverlapRectangle(XnaVector2 centerPx, XnaVector2 sizePx, CollisionCategory categoryMask = CollisionCategory.All, Predicate<RigidBody2D>? filter = null)
        {
            var binding = GetActiveBindingOrNull();
            if (binding == null) return Array.Empty<RigidBody2D>();
            var half = sizePx * 0.5f;
            var lo = (centerPx - half).ToPhysics();
            var hi = (centerPx + half).ToPhysics();
            var aabb = new nkast.Aether.Physics2D.Collision.AABB(ref lo, ref hi);
            var set = new HashSet<RigidBody2D>();
            binding.World.QueryAABB(fix =>
            {
                if (fix == null || !(fix.Tag is RigidBody2D rb)) return true;
                if (!CollidesWithCategory(fix, categoryMask)) return true;
                if (filter != null && !filter(rb)) return true;
                set.Add(rb);
                return true; // 继续收集
            }, aabb);
            var arr = new RigidBody2D[set.Count];
            set.CopyTo(arr);
            return arr;
        }

        /// <summary>
        /// 圆形重叠检测：返回所有与圆(centerPx,radiusPx) 相交的刚体。
        /// 先通过 QueryAABB 粗筛，再用圆心距离精筛（避免 AABB 边角的误报）。
        /// </summary>
        public static RigidBody2D[] OverlapCircle(XnaVector2 centerPx, float radiusPx, CollisionCategory categoryMask = CollisionCategory.All, Predicate<RigidBody2D>? filter = null)
        {
            var binding = GetActiveBindingOrNull();
            if (binding == null) return Array.Empty<RigidBody2D>();
            var size = new XnaVector2(radiusPx * 2f);
            // 先用矩形 AABB 粗筛
            var candidates = OverlapRectangle(centerPx, size, categoryMask, filter);
            if (candidates.Length == 0) return candidates;
            // 再精筛：计算圆心到碰撞体 AABB 的最近点距离（简化版）
            var r2 = radiusPx * radiusPx;
            var c = centerPx;
            var list = new List<RigidBody2D>(candidates.Length);
            foreach (var rb in candidates)
            {
                if (rb.Fixture == null) continue;
                rb.Fixture.GetAABB(out var aabb, 0);
                XnaVector2 closest;
                closest.X = MathHelper.Clamp(c.X, aabb.LowerBound.X * PhysicsController.PixelsPerMeter, aabb.UpperBound.X * PhysicsController.PixelsPerMeter);
                closest.Y = MathHelper.Clamp(c.Y, aabb.LowerBound.Y * PhysicsController.PixelsPerMeter, aabb.UpperBound.Y * PhysicsController.PixelsPerMeter);
                float dx = c.X - closest.X, dy = c.Y - closest.Y;
                if (dx * dx + dy * dy <= r2) list.Add(rb);
            }
            return list.ToArray();
        }

        // ---------- 内部辅助 ----------

        private static ScenePhysicsBinding? GetActiveBindingOrNull()
        {
            if (_instance == null) return null;
            _instance.EnsureInitialized();
            var scene = _instance._game.Scenes.Current;
            if (scene == null) return null;
            _bindings.TryGetValue(scene, out var b);
            return b;
        }

        private static bool CollidesWithCategory(Fixture fix, CollisionCategory mask)
        {
            if (mask == CollisionCategory.All) return true;
            var cat = (CollisionCategory)fix.CollisionCategories;
            return (cat & mask) != 0;
        }

        private static List<RaycastHit2D>? RaycastInternal(ScenePhysicsBinding binding, XnaVector2 originPx, XnaVector2 dir, float maxDistPx, CollisionCategory categoryMask, Predicate<RigidBody2D>? filter, bool allHits)
        {
            // 1) 预处理方向/距离
            if (dir == XnaVector2.Zero) return null;
            float len = dir.Length();
            var n = dir / len; // 归一化方向
            float actualMax = maxDistPx;
            if (actualMax <= 0f) return null;
            // 2) 像素 → 米：起点与终点
            var p1 = originPx.ToPhysics();
            var p2 = new AetherMath.Vector2(
                p1.X + n.X * actualMax * MetersPerPixel,
                p1.Y + n.Y * actualMax * MetersPerPixel);
            // 3) 收集命中（Aether 回调顺序不保证距离，先收集再排序）
            var hits = new List<(float frac, RaycastHit2D hit)>(allHits ? 8 : 1);
            binding.World.RayCast((fix, point, normal, fraction) =>
            {
                if (fix == null || !(fix.Tag is RigidBody2D rb)) return -1f; // -1=跳过此 fixture 继续
                if (!CollidesWithCategory(fix, categoryMask)) return -1f;
                if (filter != null && !filter(rb)) return -1f;
                var hit = new RaycastHit2D(
                    rb: rb,
                    point: new XnaVector2(point.X * PixelsPerMeter, point.Y * PixelsPerMeter),
                    normal: new XnaVector2(normal.X, normal.Y),
                    fraction: fraction,
                    distance: fraction * actualMax);
                hits.Add((fraction, hit));
                return allHits ? -1f : fraction; // 取最近命中时，返回最小 fraction 让 Aether 截取射线到此为止（更高效）
            }, p1, p2);
            if (hits.Count == 0) return null;
            hits.Sort((a, b) => a.frac.CompareTo(b.frac));
            var result = new List<RaycastHit2D>(hits.Count);
            foreach (var h in hits) result.Add(h.hit);
            return result;
        }

        /// <summary>
        /// 释放控制器：解除场景切换监听、销毁全部场景绑定并清空单例。
        /// </summary>
        public void Dispose()
        {
            _game.SceneStackChanged -= OnSceneChanged;
            foreach (var kv in _bindings) kv.Value.Dispose();
            _bindings.Clear();
            if (_instance == this) _instance = null;
            Enabled = false;
        }
    }
}
