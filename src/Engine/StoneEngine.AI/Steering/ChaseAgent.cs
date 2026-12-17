using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.AI.Navigation;

namespace StoneEngine.AI.Steering
{
    /// <summary>
    /// 追击者的运行模式。
    /// </summary>
    public enum ChaseMode
    {
        /// <summary>空闲（尚未开始、已 <see cref="ChaseAgent.Reset"/>，或组件侧找不到目标）。</summary>
        Idle,
        /// <summary>直接追击：无网格，或目标在直接追击距离内且视线条件满足，朝目标（预测点）Pursuit/Arrive。</summary>
        Direct,
        /// <summary>寻路跟随：沿 A* 折线路径向下一路点移动。</summary>
        PathFollowing,
        /// <summary>已到达：距离目标 &lt;= 停止距离且视线条件满足，速度清零。</summary>
        Arrived,
        /// <summary>无可行路径：寻路失败（NoPath/InvalidStart/InvalidGoal/BudgetExceeded 等），停住等待重寻路触发。</summary>
        NoPath,
    }

    /// <summary>
    /// 追击参数（与 <see cref="ChaseAgent"/> 解耦，便于 <c>Clone()</c> 做预设/组件同步）。
    /// 所有速度/距离单位均为世界单位（通常为像素），时间单位为秒。
    /// </summary>
    public sealed class ChaseSettings
    {
        /// <summary>最大移动速度（单位/秒）。默认 120。</summary>
        public float MaxSpeed { get; set; } = 120f;

        /// <summary>速度逼近的最大加速度（单位/秒²）；决定加速/转向快慢。默认 600。</summary>
        public float Acceleration { get; set; } = 600f;

        /// <summary>停止距离：与目标距离 &lt;= 该值即进入 <see cref="ChaseMode.Arrived"/>（视线条件满足时）。默认 8。</summary>
        public float StopDistance { get; set; } = 8f;

        /// <summary>Arrive 减速半径：进入该半径后按距离线性减速。默认 48。</summary>
        public float ArriveSlowRadius { get; set; } = 48f;

        /// <summary>
        /// 重寻路间隔（秒）：自进入寻路/上次间隔重寻路起累计达到该时间即重算一次路径（&lt;= 0 表示每帧都重算）。默认 0.35。
        /// <para>目标移动、网格 Version 变化、卡住等「立即重寻路」不重置该计时；仅间隔触发时归零。</para>
        /// </summary>
        public float RepathInterval { get; set; } = 0.35f;

        /// <summary>直接追击距离：有网格时，与目标距离 &lt;= 该值且视线条件满足才可切换为直接追击；&lt;= 0 表示禁用直接追击。默认 160。</summary>
        public float DirectChaseRange { get; set; } = 160f;

        /// <summary>目标移动容差：自上次寻路以来目标位移超过该值立即重寻路。默认 24。</summary>
        public float TargetMoveTolerance { get; set; } = 24f;

        /// <summary>直接追击（以及到点判定）是否要求视线畅通（有网格时用 <c>NavGrid.HasLineOfSight</c> 判定）。默认 true。</summary>
        public bool RequireLineOfSightForDirect { get; set; } = true;

        /// <summary>有网格时是否允许在 <see cref="DirectChaseRange"/> 内直接追击；为 false 时一律寻路跟随。默认 true。</summary>
        public bool UseDirectChase { get; set; } = true;

        /// <summary>卡住恢复窗口（秒）：路径跟随中，该时间窗口内实际位移小于 <c>max(2, MaxSpeed * 0.1 * StuckRecoverySeconds)</c> 时强制重寻路一次；&lt;= 0 关闭卡住检测。默认 0.6。</summary>
        public float StuckRecoverySeconds { get; set; } = 0.6f;

        /// <summary>创建当前参数的独立副本（修改副本不影响原对象）。</summary>
        /// <returns>新的 <see cref="ChaseSettings"/> 实例，全部字段逐一复制。</returns>
        public ChaseSettings Clone() => new()
        {
            MaxSpeed = MaxSpeed,
            Acceleration = Acceleration,
            StopDistance = StopDistance,
            ArriveSlowRadius = ArriveSlowRadius,
            RepathInterval = RepathInterval,
            DirectChaseRange = DirectChaseRange,
            TargetMoveTolerance = TargetMoveTolerance,
            RequireLineOfSightForDirect = RequireLineOfSightForDirect,
            UseDirectChase = UseDirectChase,
            StuckRecoverySeconds = StuckRecoverySeconds,
        };
    }

    /// <summary>
    /// <see cref="ChaseAgent.Update"/> 单步结果快照（只读值类型，便于测试/调试面板/叠加层读取）。
    /// </summary>
    public readonly struct ChaseStep
    {
        /// <summary>构造单步结果。</summary>
        /// <param name="mode">本步决策模式。</param>
        /// <param name="position">本步结束后的位置。</param>
        /// <param name="velocity">本步结束后的速度。</param>
        /// <param name="targetPosition">本步使用的目标位置。</param>
        /// <param name="distanceToTarget">本步结束后位置到目标的距离。</param>
        /// <param name="hasLineOfSight">本步决策时是否有视线（无网格视为 true）。</param>
        /// <param name="repathed">本步是否执行了寻路/重寻路（调用了 A*）。</param>
        /// <param name="path">本步涉及的路径（失败/NoPath 时为失败结果；直接追击/到点为 null）。</param>
        /// <param name="pathStatus">本步路径状态（直接追击/到点为 null）。</param>
        public ChaseStep(
            ChaseMode mode,
            Vector2 position,
            Vector2 velocity,
            Vector2 targetPosition,
            float distanceToTarget,
            bool hasLineOfSight,
            bool repathed = false,
            NavPath? path = null,
            NavPathStatus? pathStatus = null)
        {
            Mode = mode;
            Position = position;
            Velocity = velocity;
            TargetPosition = targetPosition;
            DistanceToTarget = distanceToTarget;
            HasLineOfSight = hasLineOfSight;
            Repathed = repathed;
            Path = path;
            PathStatus = pathStatus;
        }

        /// <summary>本步决策得到的模式。</summary>
        public ChaseMode Mode { get; }

        /// <summary>本步结束后的自身位置。</summary>
        public Vector2 Position { get; }

        /// <summary>本步结束后的自身速度。</summary>
        public Vector2 Velocity { get; }

        /// <summary>本步使用的目标位置。</summary>
        public Vector2 TargetPosition { get; }

        /// <summary>本步结束后与目标的距离。</summary>
        public float DistanceToTarget { get; }

        /// <summary>本步决策时目标是否可见（无网格视为无遮挡 = true）。</summary>
        public bool HasLineOfSight { get; }

        /// <summary>本步是否执行了寻路/重寻路（调用了 A*；失败也算执行过一次重寻路尝试）。</summary>
        public bool Repathed { get; }

        /// <summary>本步涉及的路径：路径跟随/部分路径/失败时为对应的 <see cref="NavPath"/>；直接追击与到点为 null。</summary>
        public NavPath? Path { get; }

        /// <summary>本步路径状态：路径跟随/部分路径/失败时为对应状态；直接追击与到点为 null。</summary>
        public NavPathStatus? PathStatus { get; }
    }

    /// <summary>
    /// 追击代理：纯逻辑（不依赖节点/场景）的追击者，负责在「直接追击（Pursuit/Arrive）」与「A* 寻路 + 折线跟随」之间自动切换。
    /// <para>
    /// 决策优先级（每步 <see cref="Update"/>）：
    /// <list type="number">
    /// <item><b>到点</b>：<c>distance &lt;= StopDistance</c> 且（无网格 / 不要求视线 / 视线畅通）⇒ <see cref="ChaseMode.Arrived"/>，速度清零、清路径；</item>
    /// <item><b>直接追击</b>：无网格，或 <c>UseDirectChase &amp;&amp; DirectChaseRange &gt; 0 &amp;&amp; distance &lt;= DirectChaseRange</c> 且（不要求视线 / 视线畅通）⇒ <see cref="ChaseMode.Direct"/>；
    /// 用目标速度做 Pursuit 预测，再以 Arrive 减速逼近（无网格时始终走本分支）；</item>
    /// <item><b>寻路跟随</b>：其余情况（有网格）⇒ 按需重寻路（首次 / 间隔到 / 目标移动超容差 / 网格版本变化 / 卡住），
    /// 随后沿折线向下一路点 Arrive 式减速，最后一点以 <c>StopDistance</c> 为停止半径；
    /// <c>Partial</c> 路径允许跟随；寻路失败 ⇒ <see cref="ChaseMode.NoPath"/>，速度清零并停住，等待下一个重寻路触发条件。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 其它约定：<c>deltaTime &lt;= 0</c> 时只做决策（模式/重寻路/到点），不推进位置与速度（到点/无路时仍清零速度）；
    /// 速度按 <c>Acceleration</c> 向期望速度逼近并钳制到 <c>MaxSpeed</c>；全程无随机数、无每帧堆分配（<see cref="Update"/> 仅在寻路时调用 A*）。
    /// </para>
    /// </summary>
    public sealed class ChaseAgent
    {
        /// <summary>Pursuit 预测的最大时间（秒）；<see cref="ChaseSettings"/> 未暴露该值。</summary>
        private const float MaxPredictionSeconds = 2f;

        /// <summary>ChaseAgent 默认寻路选项：允许部分路径、允许平滑；调用方传入的 <see cref="PathfindingOptions"/> 会整体覆盖它。</summary>
        private static readonly PathfindingOptions DefaultPathOptions = new()
        {
            AllowPartialPath = true,
            SmoothPath = true,
        };

        private Vector2 _position;
        private Vector2 _velocity;
        private ChaseSettings _settings;

        private ChaseMode _mode = ChaseMode.Idle;
        private NavPath? _currentPath;
        private NavPath? _failedPath;
        private int _currentWaypointIndex;
        private int _repathCount;
        private Vector2 _lastKnownTargetPosition;

        // 重寻路触发状态
        private float _repathTimer;
        private bool _hasPathAttempt;
        private NavGrid? _lastPathGrid;
        private int _lastPathGridVersion;
        private Vector2 _lastPathTarget;

        // 卡住检测状态（路径跟随窗口）
        private bool _stuckTracking;
        private Vector2 _stuckAnchor;
        private float _stuckTimer;

        /// <summary>
        /// 创建追击代理。
        /// </summary>
        /// <param name="position">初始位置（默认原点）。</param>
        /// <param name="settings">初始参数；为 null 时使用默认 <see cref="ChaseSettings"/>。传入的实例会被直接持有（不复制）。</param>
        public ChaseAgent(Vector2 position = default, ChaseSettings? settings = null)
        {
            _position = position;
            _settings = settings ?? new ChaseSettings();
            _lastKnownTargetPosition = position;
            _lastPathTarget = position;
            _stuckAnchor = position;
        }

        /// <summary>当前位置（世界坐标）。组件每帧写入节点世界坐标；也可直接设置（瞬移）。</summary>
        public Vector2 Position
        {
            get => _position;
            set => _position = value;
        }

        /// <summary>当前速度（单位/秒）。</summary>
        public Vector2 Velocity
        {
            get => _velocity;
            set => _velocity = value;
        }

        /// <summary>追击参数；赋 null 时回退为默认参数实例。</summary>
        public ChaseSettings Settings
        {
            get => _settings;
            set => _settings = value ?? new ChaseSettings();
        }

        /// <summary>当前正在跟随的路径；直接追击、到点、空闲或寻路失败时为 null。</summary>
        public NavPath? CurrentPath => _currentPath;

        /// <summary>最近一步决策得到的模式。</summary>
        public ChaseMode Mode => _mode;

        /// <summary>累计重寻路次数（每次调用 A* 计 1 次，含失败尝试；<see cref="Reset"/> 清零）。</summary>
        public int RepathCount => _repathCount;

        /// <summary>最近一次 <see cref="Update"/> 传入的目标位置（最已知目标位置）。</summary>
        public Vector2 LastKnownTargetPosition => _lastKnownTargetPosition;

        /// <summary>当前跟随路径的下一路点下标（<see cref="CurrentPath"/> 的 <c>Points</c> 索引）；无路径时为 0。</summary>
        public int CurrentWaypointIndex => _currentWaypointIndex;

        /// <summary>
        /// 重置运行态：位置设为 <paramref name="position"/>，清速度、路径、重寻路计时与计数、卡住窗口，模式回到 <see cref="ChaseMode.Idle"/>。
        /// 不修改 <see cref="Settings"/>。
        /// </summary>
        /// <param name="position">重置后的位置。</param>
        public void Reset(Vector2 position)
        {
            _position = position;
            _velocity = Vector2.Zero;
            _mode = ChaseMode.Idle;
            _currentPath = null;
            _failedPath = null;
            _currentWaypointIndex = 0;
            _repathCount = 0;
            _lastKnownTargetPosition = position;
            _repathTimer = 0f;
            _hasPathAttempt = false;
            _lastPathGrid = null;
            _lastPathGridVersion = 0;
            _lastPathTarget = position;
            _stuckTracking = false;
            _stuckAnchor = position;
            _stuckTimer = 0f;
        }

        /// <summary>
        /// 推进一步追击决策与运动。
        /// </summary>
        /// <param name="deltaTime">帧时长（秒）；&lt;= 0 时只做决策不移动。</param>
        /// <param name="targetPosition">目标当前位置。</param>
        /// <param name="targetVelocity">目标当前速度（用于直接追击的 Pursuit 预测）。</param>
        /// <param name="grid">导航网格；null 表示无网格（始终直接追击）。</param>
        /// <param name="pathOptions">寻路选项；null 时使用「AllowPartialPath=true, SmoothPath=true」默认值（其余为契约默认）。</param>
        /// <returns>本步结果快照（模式、位置、速度、路径、是否重寻路等）。</returns>
        public ChaseStep Update(float deltaTime, Vector2 targetPosition, Vector2 targetVelocity, NavGrid? grid = null, PathfindingOptions? pathOptions = null)
        {
            ChaseSettings settings = _settings;
            float dt = deltaTime > 0f ? deltaTime : 0f;
            bool hasGrid = grid != null;

            _lastKnownTargetPosition = targetPosition;

            bool hasLineOfSight = !hasGrid || grid!.HasLineOfSight(_position, targetPosition);
            bool requireLineOfSight = settings.RequireLineOfSightForDirect;
            bool lineOfSightSatisfied = !hasGrid || !requireLineOfSight || hasLineOfSight;
            float distance = Vector2.Distance(_position, targetPosition);

            // ① 到点：dist <= StopDistance 且（无网格 / 不要求视线 / 视线通）
            if (distance <= settings.StopDistance && lineOfSightSatisfied)
            {
                _mode = ChaseMode.Arrived;
                ClearPathState();
                _repathTimer = 0f;
                ResetStuckTracking();
                _velocity = Vector2.Zero;
                return new ChaseStep(ChaseMode.Arrived, _position, _velocity, targetPosition,
                    Vector2.Distance(_position, targetPosition), hasLineOfSight);
            }

            // ② 无网格，或有网格且满足直接追击条件 ⇒ 直接 Pursuit/Arrive
            bool directEligible = !hasGrid
                || (settings.UseDirectChase
                    && settings.DirectChaseRange > 0f
                    && distance <= settings.DirectChaseRange
                    && (!requireLineOfSight || hasLineOfSight));
            if (directEligible)
            {
                _mode = ChaseMode.Direct;
                ClearPathState();
                _repathTimer = 0f;
                ResetStuckTracking();
                if (dt > 0f)
                {
                    Vector2 predicted = PredictTargetPosition(targetPosition, targetVelocity);
                    Vector2 desired = SteeringBehaviors.Arrive(_position, predicted, settings.MaxSpeed, settings.ArriveSlowRadius, settings.StopDistance);
                    Integrate(desired, settings, dt);
                }
                return new ChaseStep(ChaseMode.Direct, _position, _velocity, targetPosition,
                    Vector2.Distance(_position, targetPosition), hasLineOfSight);
            }

            // ③ 有网格且不满足直接追击 ⇒ 寻路 + 折线跟随（此处 grid 必非 null）
            return UpdatePathFollowing(dt, targetPosition, grid!, pathOptions, hasLineOfSight);
        }

        /// <summary>寻路/重寻路 + 路径跟随分支。</summary>
        private ChaseStep UpdatePathFollowing(float dt, Vector2 targetPosition, NavGrid grid, PathfindingOptions? pathOptions, bool hasLineOfSight)
        {
            ChaseSettings settings = _settings;
            _repathTimer += dt;

            // 卡住检测：仅在路径跟随中（已有路径）累计窗口；窗口结束时位移不足则本次强制重寻路
            bool stuckTriggered = false;
            if (_currentPath != null && settings.StuckRecoverySeconds > 0f)
            {
                if (!_stuckTracking)
                {
                    _stuckTracking = true;
                    _stuckAnchor = _position;
                    _stuckTimer = 0f;
                }
                _stuckTimer += dt;
                if (_stuckTimer >= settings.StuckRecoverySeconds)
                {
                    float threshold = MathF.Max(2f, settings.MaxSpeed * 0.1f * settings.StuckRecoverySeconds);
                    stuckTriggered = Vector2.Distance(_position, _stuckAnchor) < threshold;
                    _stuckAnchor = _position;
                    _stuckTimer = 0f;
                }
            }
            else
            {
                _stuckTracking = false;
            }

            bool firstAttempt = !_hasPathAttempt;
            bool gridChanged = !ReferenceEquals(_lastPathGrid, grid) || _lastPathGridVersion != grid.Version;
            float tolerance = settings.TargetMoveTolerance > 0f ? settings.TargetMoveTolerance : 0f;
            bool targetMoved = Vector2.DistanceSquared(targetPosition, _lastPathTarget) > tolerance * tolerance;
            bool intervalDue = settings.RepathInterval <= 0f || _repathTimer >= settings.RepathInterval;
            bool needRepath = firstAttempt || gridChanged || targetMoved || intervalDue || stuckTriggered;

            NavPath? stepPath;
            NavPathStatus? stepPathStatus;
            bool repathed = false;

            if (needRepath)
            {
                NavPath? result = AStarPathfinder.FindPath(grid, _position, targetPosition, pathOptions ?? DefaultPathOptions);
                repathed = true;
                _repathCount++;
                _hasPathAttempt = true;
                _lastPathGrid = grid;
                _lastPathGridVersion = grid.Version;
                _lastPathTarget = targetPosition;
                // 间隔计时：仅当本次由「间隔到」触发时归零；首次寻路/目标移动/网格变化/卡住等立即重寻路不重置计时，
                // 使周期重寻路始终按“进入寻路（或上次间隔重寻路）起累计 RepathInterval”的节拍触发。
                if (intervalDue) _repathTimer = 0f;
                stepPath = result;
                stepPathStatus = result?.Status;

                if (result != null && result.Success && result.Points != null && result.Points.Count > 0)
                {
                    _currentPath = result;
                    _failedPath = null;
                    _currentWaypointIndex = 0;
                    if (settings.StuckRecoverySeconds > 0f && !_stuckTracking)
                    {
                        _stuckTracking = true;
                        _stuckAnchor = _position;
                        _stuckTimer = 0f;
                    }
                }
                else
                {
                    // 寻路失败（NoPath / InvalidStart / InvalidGoal / BudgetExceeded / 空路径等）⇒ 停住等待下次触发
                    _currentPath = null;
                    _failedPath = result;
                    _currentWaypointIndex = 0;
                    _stuckTracking = false;
                    _mode = ChaseMode.NoPath;
                    _velocity = Vector2.Zero;
                    return new ChaseStep(ChaseMode.NoPath, _position, _velocity, targetPosition,
                        Vector2.Distance(_position, targetPosition), hasLineOfSight, repathed: true, stepPath, stepPathStatus);
                }
            }
            else if (_currentPath != null)
            {
                stepPath = _currentPath;
                stepPathStatus = _currentPath.Status;
            }
            else
            {
                // NoPath 稳态：保留失败结果用于上报，停住等待重寻路触发
                _mode = ChaseMode.NoPath;
                _velocity = Vector2.Zero;
                return new ChaseStep(ChaseMode.NoPath, _position, _velocity, targetPosition,
                    Vector2.Distance(_position, targetPosition), hasLineOfSight, repathed: false, _failedPath, _failedPath?.Status);
            }

            // 跟随折线：向下一路点 Arrive 式减速；最后一点用 StopDistance 作为停止半径
            NavPath path = _currentPath!;
            IReadOnlyList<Vector2> points = path.Points;
            int count = points.Count;
            float waypointTolerance = MathF.Max(2f, MathF.Min(settings.StopDistance, grid.CellSize * 0.25f));
            float waypointToleranceSq = waypointTolerance * waypointTolerance;
            while (_currentWaypointIndex < count - 1
                && Vector2.DistanceSquared(_position, points[_currentWaypointIndex]) <= waypointToleranceSq)
            {
                _currentWaypointIndex++;
            }
            if (_currentWaypointIndex >= count) _currentWaypointIndex = count - 1;

            Vector2 waypoint = points[_currentWaypointIndex];
            bool isLastWaypoint = _currentWaypointIndex == count - 1;
            float stopRadius = isLastWaypoint ? settings.StopDistance : 0f;
            Vector2 desiredVelocity = SteeringBehaviors.Arrive(_position, waypoint, settings.MaxSpeed, settings.ArriveSlowRadius, stopRadius);
            if (dt > 0f)
            {
                Integrate(desiredVelocity, settings, dt);
            }

            _mode = ChaseMode.PathFollowing;
            return new ChaseStep(ChaseMode.PathFollowing, _position, _velocity, targetPosition,
                Vector2.Distance(_position, targetPosition), hasLineOfSight, repathed, stepPath, stepPathStatus);
        }

        /// <summary>
        /// 直接追击：预测目标未来位置（Pursuit 思想），随后交给 Arrive 减速逼近。
        /// <para>预测时间取 <c>distance / max(自身速度, 目标速度)</c>（两者都近乎静止时取 <c>maxPrediction</c>），
        /// 并钳制到 [0, maxPrediction]。用两者速度较大者作参考可避免「目标迎面走来时预测点越过自身导致后退」与
        /// 「目标瞬移导致预测点飞到极远」两类失真。</para>
        /// </summary>
        private Vector2 PredictTargetPosition(Vector2 targetPosition, Vector2 targetVelocity)
        {
            if (targetVelocity.LengthSquared() <= 1e-8f) return targetPosition;
            float distance = Vector2.Distance(_position, targetPosition);
            float referenceSpeed = MathF.Max(_velocity.Length(), targetVelocity.Length());
            float time = referenceSpeed > 1e-4f ? distance / referenceSpeed : MaxPredictionSeconds;
            if (time > MaxPredictionSeconds) time = MaxPredictionSeconds;
            if (time < 0f) time = 0f;
            return targetPosition + targetVelocity * time;
        }

        /// <summary>按加速度上限把速度逼近期望速度，钳制到最大速度后积分位置。</summary>
        private void Integrate(Vector2 desiredVelocity, ChaseSettings settings, float dt)
        {
            Vector2 velocity = _velocity;
            Vector2 delta = desiredVelocity - velocity;
            float maxDelta = MathF.Max(0f, settings.Acceleration) * dt;
            float deltaLenSq = delta.LengthSquared();
            if (deltaLenSq > maxDelta * maxDelta)
            {
                delta = maxDelta > 0f ? delta * (maxDelta / MathF.Sqrt(deltaLenSq)) : Vector2.Zero;
            }
            velocity += delta;

            float maxSpeed = MathF.Max(0f, settings.MaxSpeed);
            float speedSq = velocity.LengthSquared();
            if (speedSq > maxSpeed * maxSpeed)
            {
                velocity = maxSpeed > 0f ? velocity * (maxSpeed / MathF.Sqrt(speedSq)) : Vector2.Zero;
            }

            _velocity = velocity;
            _position += velocity * dt;
        }

        /// <summary>清空路径与重寻路基准（进入直接追击/到点时调用；下次进入寻路会立即重算）。</summary>
        private void ClearPathState()
        {
            _currentPath = null;
            _failedPath = null;
            _currentWaypointIndex = 0;
            _hasPathAttempt = false;
            _lastPathGrid = null;
            _lastPathGridVersion = 0;
        }

        /// <summary>清空卡住检测窗口（重新开始累计）。</summary>
        private void ResetStuckTracking()
        {
            _stuckTracking = false;
            _stuckAnchor = _position;
            _stuckTimer = 0f;
        }
    }
}