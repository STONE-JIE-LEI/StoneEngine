using System;
using Microsoft.Xna.Framework;
using StoneEngine.AI.Navigation;
using StoneEngine.AI.Perception;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.AI.Components
{
    /// <summary>
    /// AI 感知组件：每帧判定目标是否「看到」（视锥 + 距离 + 视线遮挡）或「听到」（听觉半径，无视角度/遮挡），
    /// 并维护最近已知目标位置与丢失时间，供追击/状态机/行为树读取。
    /// <para>
    /// 判定口径：
    /// <list type="bullet">
    /// <item>朝向 <see cref="FacingDirection"/> 取节点 <c>Transform.GetWorldRotation2D()</c> 的弧度 → <c>(cos, sin)</c>；</item>
    /// <item>视线遮挡用 <c>Grid?.HasLineOfSight</c>（<see cref="Grid"/> 为 null 视为无遮挡）；</item>
    /// <item>目标解析与 <see cref="ChaseAgentComponent"/> 相同：显式 <see cref="TargetNode"/> 优先，其次 <see cref="TargetNodeName"/>，
    /// 名称未命中再回退 <see cref="TargetTag"/>；多个候选取最近者；</item>
    /// <item>看到：更新 <see cref="LastKnownTargetPosition"/> 并清零 <see cref="TimeSinceLastSeen"/>；听到（未看到）：也更新最近位置但不算看到，
    /// <see cref="TimeSinceLastSeen"/> 继续累加；两者皆否时只累加时间；</item>
    /// <item><c>HasTarget = CanSeeTarget || CanHearTarget</c>；<see cref="DetectedTarget"/> 仅在当前看到或听到时为该目标节点，否则为 null。</item>
    /// <item>编辑态（<c>Scene.IsEditorScene == true</c>）跳过逐帧扫描，保留上次结果；F6 视口预览 / F5 Player（<c>SceneAssetScene</c>）照常感知。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class AIPerceptionComponent : UpdateableComponent
    {
        /// <summary>检查器分组名。</summary>
        private const string Category = "AI 感知";

        private NavGrid? _grid;
        private Func<Vector2, Vector2, bool>? _gridLineOfSight;
        private Node? _detectedTarget;
        private bool _canSeeTarget;
        private bool _canHearTarget;
        private Vector2 _lastKnownTargetPosition;
        private float _timeSinceLastSeen;

        /// <summary>运行期导航网格（由 <c>SceneAIBinder</c> 装载，或测试/脚本直接赋值）；为 null 时视线无遮挡。</summary>
        public NavGrid? Grid
        {
            get => _grid;
            set
            {
                if (ReferenceEquals(_grid, value)) return;
                _grid = value;
                // 缓存委托，避免每帧方法组转换分配
                _gridLineOfSight = value != null ? value.HasLineOfSight : null;
            }
        }

        /// <summary>显式目标节点（优先于 <see cref="TargetNodeName"/> / <see cref="TargetTag"/>）。</summary>
        public Node? TargetNode { get; set; }

        /// <summary>导航网格资产名（.ainav，由 <c>SceneAIBinder</c> 装载到 <see cref="Grid"/>）。</summary>
        [SceneProperty(Category = Category, Label = "导航网格资产", Order = 0, AssetType = ScenePropertyAssetType.NavGrid)]
        public string NavGridAsset { get; set; } = string.Empty;

        /// <summary>目标节点名：按节点 <c>Name</c> 精确匹配（多个候选取离自己最近者）。</summary>
        [SceneProperty(Category = Category, Label = "目标节点名", Order = 1)]
        public string TargetNodeName { get; set; } = string.Empty;

        /// <summary>目标标签：按 <c>Node.Tag?.ToString()</c> 精确匹配（节点名未命中时回退到本项）。</summary>
        [SceneProperty(Category = Category, Label = "目标标签", Order = 2)]
        public string TargetTag { get; set; } = string.Empty;

        /// <summary>视野距离（世界单位）；小于等于 0 时什么都看不到（即使目标与自身同点）。默认 240。</summary>
        [SceneProperty(Category = Category, Label = "视野距离", Order = 3, Min = 0, Max = 4000, Step = 10)]
        public float VisionRange { get; set; } = 240f;

        /// <summary>总视锥角（度）：90 表示朝向左右各 45°；大于等于 360 视为全向。默认 90。</summary>
        [SceneProperty(Category = Category, Label = "视野角度", Order = 4, Min = 0, Max = 360, Step = 5, HoverTip = "总视锥角（度）：90 = 朝向左右各 45°；360 = 全向。")]
        public float VisionAngleDegrees { get; set; } = 90f;

        /// <summary>听觉半径（世界单位）：距离小于等于该值即可听到（无视角度与遮挡）。默认 120。</summary>
        [SceneProperty(Category = Category, Label = "听觉半径", Order = 5, Min = 0, Max = 4000, Step = 10)]
        public float HearingRange { get; set; } = 120f;

        /// <summary>当前被感知到的目标节点（看到或听到时为解析到的目标；否则为 null）。</summary>
        public Node? DetectedTarget => _detectedTarget;

        /// <summary>是否感知到目标：<c>CanSeeTarget || CanHearTarget</c>。</summary>
        public bool HasTarget => _canSeeTarget || _canHearTarget;

        /// <summary>最近一次 Update 中目标是否在视锥内且视线畅通。</summary>
        public bool CanSeeTarget => _canSeeTarget;

        /// <summary>最近一次 Update 中目标是否在听觉半径内（无视角度/遮挡）。</summary>
        public bool CanHearTarget => _canHearTarget;

        /// <summary>最近一次看到或听到目标时的目标世界位置（从未感知到时为原点；失去目标后保留旧值）。</summary>
        public Vector2 LastKnownTargetPosition => _lastKnownTargetPosition;

        /// <summary>距最近一次「看到」目标的时间（秒）；看到时清零，否则按帧时长累加（听到不算看到）。</summary>
        public float TimeSinceLastSeen => _timeSinceLastSeen;

        /// <summary>节点当前朝向单位向量：由 <c>Transform.GetWorldRotation2D()</c> 的弧度取 (cos, sin)；未挂载节点时为 +X。</summary>
        public Vector2 FacingDirection
        {
            get
            {
                Node? node = MountNode;
                if (node == null) return new Vector2(1f, 0f);
                float radians = node.Transform.GetWorldRotation2D();
                return new Vector2(MathF.Cos(radians), MathF.Sin(radians));
            }
        }

        /// <summary>最近一次 Update 解析到的目标节点（无论是否在感知范围内；未找到为 null）。</summary>
        public Node? ResolvedTarget { get; private set; }

        /// <summary>
        /// 每帧感知判定。
        /// <para><c>Enabled</c> 为 false 时直接返回（保留上次结果，不累加时间）。</para>
        /// </summary>
        /// <param name="gameTime">当前帧时间（使用 <c>ElapsedGameTime</c> 累加 <see cref="TimeSinceLastSeen"/>）。</param>
        protected override void UpdateCore(GameTime gameTime)
        {
            if (!Enabled) return;
            Node? node = MountNode;
            if (node == null) return;
            // 编辑态不自动扫描（叠加层自己解析目标节点绘制视锥/目标环）；F6/F5 照常运行。
            if (node.OwnerScene?.IsEditorScene == true) return;

            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            if (dt < 0f) dt = 0f;

            Vector2 observer = node.Transform.GetWorldPosition2D();
            Vector2 facing = FacingDirection;

            Node? target = AITargetResolver.Resolve(node, TargetNode, TargetNodeName, TargetTag, observer);
            ResolvedTarget = target;

            bool canSee = false;
            bool canHear = false;
            if (target != null)
            {
                Vector2 targetPosition = target.Transform.GetWorldPosition2D();
                canSee = PerceptionMath.CanSee(observer, facing, targetPosition, VisionRange, VisionAngleDegrees, _gridLineOfSight);
                canHear = PerceptionMath.CanHear(observer, targetPosition, HearingRange);

                if (canSee)
                {
                    _lastKnownTargetPosition = targetPosition;
                    _timeSinceLastSeen = 0f;
                }
                else
                {
                    _timeSinceLastSeen += dt;
                    if (canHear) _lastKnownTargetPosition = targetPosition;
                }
            }
            else
            {
                _timeSinceLastSeen += dt;
            }

            _canSeeTarget = canSee;
            _canHearTarget = canHear;
            _detectedTarget = (canSee || canHear) ? target : null;
        }
    }
}
