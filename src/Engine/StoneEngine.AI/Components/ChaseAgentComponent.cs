using System;
using Microsoft.Xna.Framework;
using StoneEngine.AI.Navigation;
using StoneEngine.AI.Steering;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.AI.Components
{
    /// <summary>
    /// 追击代理组件：把 <see cref="ChaseAgent"/> 挂到场景节点上，按 <c>TargetNode</c>/<c>TargetNodeName</c>/<c>TargetTag</c>
    /// 解析目标，驱动代理并在 <see cref="MoveTransform"/> 为 true 时把世界位移换算为本地增量写回节点 Transform。
    /// <para>
    /// 设计要点：
    /// <list type="bullet">
    /// <item>只移动节点 Transform（<c>AddPosition2D</c>），<b>不直接写 RigidBody2D</b>；需要物理驱动时关闭 <see cref="MoveTransform"/>，
    /// 由外部读取 <c>Agent.Velocity</c> 自行施加力/速度。</item>
    /// <item>组件属性（<see cref="MaxSpeed"/> 等）每帧同步进 <c>Agent.Settings</c>；<c>ArriveSlowRadius</c>/<c>TargetMoveTolerance</c>/
    /// <c>StuckRecoverySeconds</c> 未暴露为场景属性，可经 <c>Agent.Settings</c> 调整（保持默认值即可）。</item>
    /// <item>找不到目标时：<c>Agent.Reset</c> → <see cref="ChaseMode.Idle"/>、速度清零、清路径；<see cref="ResolvedTarget"/> 为 null。</item>
    /// <item>寻路网格由 <c>SceneAIBinder</c> 按 <see cref="NavGridAsset"/> 装载进 <see cref="Grid"/>。</item>
    /// <item>编辑态（<c>Scene.IsEditorScene == true</c>，即编辑器 <c>EditorScene</c>）跳过逐帧模拟：避免编辑场景里 Enemy 自行移动；
    /// F6 视口预览 / F5 Player 走 <c>SceneAssetScene</c>（<c>IsEditorScene == false</c>），照常追击。编辑期叠加层自行解析目标/朝向绘制。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class ChaseAgentComponent : UpdateableComponent
    {
        /// <summary>检查器分组名。</summary>
        private const string Category = "AI 追击";

        private Node? _velocityTarget;
        private Vector2 _lastTargetPosition;
        private bool _hasLastTargetPosition;

        /// <summary>构造组件并创建默认参数的 <see cref="Agent"/>。</summary>
        public ChaseAgentComponent()
        {
            Agent = new ChaseAgent(Vector2.Zero, new ChaseSettings());
        }

        /// <summary>导航网格资产名（.ainav，由 <c>SceneAIBinder</c> 装载到 <see cref="Grid"/>）。</summary>
        [SceneProperty(Category = Category, Label = "导航网格资产", Order = 0, AssetType = ScenePropertyAssetType.NavGrid)]
        public string NavGridAsset { get; set; } = string.Empty;

        /// <summary>目标节点名：按节点 <c>Name</c> 精确匹配（多个候选取离自己最近者）。显式 <see cref="TargetNode"/> 优先。</summary>
        [SceneProperty(Category = Category, Label = "目标节点名", Order = 1)]
        public string TargetNodeName { get; set; } = string.Empty;

        /// <summary>目标标签：按 <c>Node.Tag?.ToString()</c> 精确匹配（多个候选取离自己最近者）；节点名未匹配时回退到本项。</summary>
        [SceneProperty(Category = Category, Label = "目标标签", Order = 2)]
        public string TargetTag { get; set; } = string.Empty;

        /// <summary>最大移动速度（世界单位/秒）。默认 120。</summary>
        [SceneProperty(Category = Category, Label = "最大速度", Order = 3, Min = 0, Max = 2000, Step = 5)]
        public float MaxSpeed { get; set; } = 120f;

        /// <summary>速度逼近的最大加速度（世界单位/秒²）。默认 600。</summary>
        [SceneProperty(Category = Category, Label = "加速度", Order = 4, Min = 0, Max = 20000, Step = 50)]
        public float Acceleration { get; set; } = 600f;

        /// <summary>停止距离：与目标距离小于等于该值即到达并停下。默认 8。</summary>
        [SceneProperty(Category = Category, Label = "停止距离", Order = 5, Min = 0, Max = 500, Step = 1, HoverTip = "与目标距离 ≤ 该值即视为到达（速度清零）；也是路径最后一点 Arrive 的停止半径。")]
        public float StopDistance { get; set; } = 8f;

        /// <summary>直接追击距离：有网格时，目标在该距离内且视线条件满足才直接追击；0 表示禁用直接追击。默认 160。</summary>
        [SceneProperty(Category = Category, Label = "直接追击距离", Order = 6, Min = 0, Max = 4000, Step = 10, HoverTip = "有导航网格时，与目标距离 ≤ 该值且视线满足才走直接追击；超出则 A* 寻路跟随。")]
        public float DirectChaseRange { get; set; } = 160f;

        /// <summary>重寻路间隔（秒）：路径跟随期间每隔该时间重算一次路径；0 表示每帧重算。默认 0.35。</summary>
        [SceneProperty(Category = Category, Label = "重寻路间隔", Order = 7, Min = 0, Max = 10, Step = 0.05)]
        public float RepathInterval { get; set; } = 0.35f;

        /// <summary>直接追击与到点是否要求视线畅通（有网格时用 <c>NavGrid.HasLineOfSight</c>）。默认 true。</summary>
        [SceneProperty(Category = Category, Label = "直接追击需视线", Order = 8)]
        public bool RequireLineOfSightForDirect { get; set; } = true;

        /// <summary>有网格时是否允许在 <see cref="DirectChaseRange"/> 内直接追击；关闭后一律寻路跟随。默认 true。</summary>
        [SceneProperty(Category = Category, Label = "启用直接追击", Order = 9)]
        public bool UseDirectChase { get; set; } = true;

        /// <summary>是否把代理位移写回节点 Transform（<c>AddPosition2D</c>）。关闭后节点不动，仅更新 <c>Agent</c> 状态供外部（如物理）读取。默认 true。</summary>
        [SceneProperty(Category = Category, Label = "移动节点", Order = 10, HoverTip = "关闭后本组件不写 Transform，只推进 Agent（位置/速度/模式）；可由脚本或物理系统接管移动。")]
        public bool MoveTransform { get; set; } = true;

        /// <summary>运行期导航网格（由 <c>SceneAIBinder</c> 装载，或测试/脚本直接赋值）；为 null 时始终直接追击。</summary>
        public NavGrid? Grid { get; set; }

        /// <summary>显式目标节点（优先于 <see cref="TargetNodeName"/> / <see cref="TargetTag"/>）。</summary>
        public Node? TargetNode { get; set; }

        /// <summary>内部追击代理（位置/速度/模式/路径的权威来源；<c>Position</c> 每帧与节点世界坐标同步）。</summary>
        public ChaseAgent Agent { get; }

        /// <summary>当前追击模式（转发 <c>Agent.Mode</c>）；找不到目标或未更新时为 <see cref="ChaseMode.Idle"/>。</summary>
        public ChaseMode Mode => Agent.Mode;

        /// <summary>当前跟随的路径（转发 <c>Agent.CurrentPath</c>）；直接追击/到点/空闲/无路时为 null。</summary>
        public NavPath? CurrentPath => Agent.CurrentPath;

        /// <summary>最近一次 Update 的决策/运动结果快照；未更新时为默认（<see cref="ChaseMode.Idle"/>）。</summary>
        public ChaseStep LastStep { get; private set; }

        /// <summary>最近一次 Update 解析到的目标节点（显式 <see cref="TargetNode"/> 优先；否则场景匹配；找不到为 null）。</summary>
        public Node? ResolvedTarget { get; private set; }

        /// <summary>
        /// 每帧驱动：同步参数 → 解析目标 → 推进 <see cref="Agent"/> → 按 <see cref="MoveTransform"/> 写回节点位置。
        /// <para>找不到目标时进入 <see cref="ChaseMode.Idle"/> 并清零速度；<c>Enabled</c> 为 false 时直接返回（不动）。</para>
        /// </summary>
        /// <param name="gameTime">当前帧时间（使用 <c>ElapsedGameTime</c>）。</param>
        protected override void UpdateCore(GameTime gameTime)
        {
            if (!Enabled) return;
            Node? node = MountNode;
            if (node == null) return;
            // 编辑态不自动追击（避免编辑器里一打开场景敌人就自己走）；F6/F5 走 SceneAssetScene，照常运行。
            if (node.OwnerScene?.IsEditorScene == true) return;

            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            SyncSettingsToAgent();

            Vector2 worldPosition = node.Transform.GetWorldPosition2D();
            Agent.Position = worldPosition;

            Node? target = AITargetResolver.Resolve(node, TargetNode, TargetNodeName, TargetTag, worldPosition);
            ResolvedTarget = target;

            if (target == null)
            {
                Agent.Reset(worldPosition);
                _velocityTarget = null;
                _hasLastTargetPosition = false;
                LastStep = new ChaseStep(ChaseMode.Idle, worldPosition, Vector2.Zero, worldPosition, 0f, false);
                return;
            }

            Vector2 targetPosition = target.Transform.GetWorldPosition2D();
            Vector2 targetVelocity = Vector2.Zero;
            if (dt > 0f)
            {
                // 目标速度用上一帧目标位置差分估算（目标切换/首帧/瞬移仅影响预测，不影响到达判定）
                if (_hasLastTargetPosition && ReferenceEquals(_velocityTarget, target))
                    targetVelocity = (targetPosition - _lastTargetPosition) / dt;
                _lastTargetPosition = targetPosition;
                _velocityTarget = target;
                _hasLastTargetPosition = true;
            }

            ChaseStep step = Agent.Update(dt, targetPosition, targetVelocity, Grid);

            if (MoveTransform && dt > 0f)
            {
                Vector2 delta = step.Position - worldPosition;
                if (delta.X != 0f || delta.Y != 0f)
                {
                    Transform transform = node.Transform;
                    Vector2 localDelta;
                    if (node.Parent == null)
                    {
                        // 根节点：世界位移即本地位移
                        localDelta = delta;
                    }
                    else
                    {
                        // 有父变换：用世界→本地差分，抵消父节点旋转/缩放/平移
                        localDelta = transform.World2DToLocal2D(step.Position) - transform.World2DToLocal2D(worldPosition);
                    }
                    transform.AddPosition2D(localDelta);
                }
            }

            // 不变式：每次 Update 后 Agent.Position 与节点世界坐标一致（含父变换与浮点误差）。
            // 若写回/父变换带来浮点误差（或 MoveTransform=false 使 Agent 位置被节点世界坐标钳制），
            // 用同步后的位置重建 LastStep，保证 LastStep.Position == Agent.Position == 节点世界坐标。
            Vector2 syncedPosition = node.Transform.GetWorldPosition2D();
            Agent.Position = syncedPosition;
            LastStep = syncedPosition == step.Position
                ? step
                : new ChaseStep(step.Mode, syncedPosition, step.Velocity, step.TargetPosition,
                    Vector2.Distance(syncedPosition, step.TargetPosition), step.HasLineOfSight,
                    step.Repathed, step.Path, step.PathStatus);
        }

        /// <summary>把组件暴露的参数同步进 <see cref="Agent"/> 的 <see cref="ChaseSettings"/>（其余设置保持现值）。</summary>
        private void SyncSettingsToAgent()
        {
            ChaseSettings settings = Agent.Settings;
            settings.MaxSpeed = MaxSpeed;
            settings.Acceleration = Acceleration;
            settings.StopDistance = StopDistance;
            settings.DirectChaseRange = DirectChaseRange;
            settings.RepathInterval = RepathInterval;
            settings.RequireLineOfSightForDirect = RequireLineOfSightForDirect;
            settings.UseDirectChase = UseDirectChase;
        }
    }

    /// <summary>
    /// AI 组件共用的目标解析助手（追击组件与感知组件共用，保证「目标解析」口径一致）。
    /// <para>
    /// 优先级：显式 <c>TargetNode</c>（非 null 即用）&gt; 按 <c>TargetNodeName</c> 精确匹配 &gt; 若节点名未匹配到则按 <c>TargetTag</c>
    /// （<c>Node.Tag?.ToString()</c> 精确匹配）回退；同类别多个候选取离自己最近者（距离相同取先遍历到者，保证确定性）。
    /// 自身节点不参与候选；只查找 <c>MountNode.OwnerScene</c> 内的节点（含后代子场景）。
    /// </para>
    /// </summary>
    internal static class AITargetResolver
    {
        /// <summary>解析目标节点；找不到返回 null。</summary>
        /// <param name="self">发起解析的节点（用于取 OwnerScene 与自身位置，并从候选中排除）。</param>
        /// <param name="explicitTarget">显式指定的目标节点（非 null 直接返回）。</param>
        /// <param name="targetName">目标节点名（精确匹配；空/null 跳过）。</param>
        /// <param name="targetTag">目标标签（<c>Node.Tag?.ToString()</c> 精确匹配；空/null 跳过）。</param>
        /// <param name="selfPosition">自身世界位置（用于最近候选比较）。</param>
        /// <returns>解析到的目标节点；无候选返回 null。</returns>
        public static Node? Resolve(Node? self, Node? explicitTarget, string? targetName, string? targetTag, Vector2 selfPosition)
        {
            if (explicitTarget != null) return explicitTarget;
            if (self == null) return null;

            bool hasName = !string.IsNullOrEmpty(targetName);
            bool hasTag = !string.IsNullOrEmpty(targetTag);
            if (!hasName && !hasTag) return null;

            Scene? scene = self.OwnerScene;
            if (scene == null) return null;

            Node? bestByName = null;
            float bestByNameDistSq = float.PositiveInfinity;
            Node? bestByTag = null;
            float bestByTagDistSq = float.PositiveInfinity;

            foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
            {
                if (ReferenceEquals(node, self) || node.IsNodeDisposed) continue;

                bool nameMatch = hasName && string.Equals(node.Name, targetName, StringComparison.Ordinal);
                bool tagMatch = hasTag && string.Equals(node.Tag?.ToString(), targetTag, StringComparison.Ordinal);
                if (!nameMatch && !tagMatch) continue;

                float distSq = Vector2.DistanceSquared(node.Transform.GetWorldPosition2D(), selfPosition);
                if (nameMatch && distSq < bestByNameDistSq)
                {
                    bestByNameDistSq = distSq;
                    bestByName = node;
                }
                if (tagMatch && distSq < bestByTagDistSq)
                {
                    bestByTagDistSq = distSq;
                    bestByTag = node;
                }
            }

            // 名称优先；仅当名称未命中任何节点时才回退到标签
            return bestByName ?? bestByTag;
        }
    }
}
