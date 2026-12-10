using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.Triggers
{
    /// <summary>
    /// 触发器目标标记组件：挂到节点上，声明「本节点可被触发器检测」及其所属触发层。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 这是一个轻量、零几何的标记组件——仅作为 <see cref="Trigger.Accepts"/> 的过滤器依据，
    /// 不持有任何判定框。
    /// </para>
    /// <para>
    /// 未挂载此组件的节点默认**不会**被任何触发器检测到（除非触发器使用自定义
    /// <see cref="Trigger.TargetFilter"/> 显式放行）。
    /// </para>
    /// </remarks>
    /// <example>
    /// 玩家节点声明为 Player 层，传送门触发器（<c>TargetMask = TriggerLayer.Player</c>）即可检测到它：
    /// <code>
    /// player.Components.Add(new TriggerTarget { Layer = TriggerLayer.Player });
    /// </code>
    /// </example>
    public sealed class TriggerTarget : IComponent
    {
        private Node? _mountNode;

        /// <summary>
        /// 获取或设置本目标所属的触发层。
        /// </summary>
        /// <value>
        /// 层标识，按位与触发器的 <see cref="Trigger.TargetMask"/> 相交即匹配。
        /// 默认 <see cref="TriggerLayer.Default"/>（即 <see cref="TriggerLayer.Layer1"/>）。
        /// </value>
        [SceneProperty(Category = "TriggerTarget", Label = "目标层", Order = 10)]
        public TriggerLayer Layer { get; set; } = TriggerLayer.Default;

        /// <summary>
        /// 获取或设置可选业务标签。
        /// </summary>
        /// <value>
        /// 自由字符串（如 "Player" / "Enemy"），供自定义 <see cref="Trigger.TargetFilter"/> 识别，
        /// 默认 <see langword="null"/>。
        /// </value>
        [SceneProperty(Category = "TriggerTarget", Label = "业务标签", Order = 11)]
        public string? Tag { get; set; }

        /// <summary>
        /// 目标自身也挂 Trigger 时，是否允许「方式 3：只按两个 Trigger 形状相交」判定。
        /// <para>默认 false（不参与形状判定）。勾选后仍需检测方 Trigger 的
        /// <see cref="Trigger.DetectTriggerShapes"/> 开启（默认开启）。</para>
        /// <para>方式 1/2（刚体碰撞体相交）不看这个开关。</para>
        /// </summary>
        [SceneProperty(Category = "TriggerTarget", Label = "形状相交判定（方式3）", Order = 12)]
        public bool UseTriggerShape { get; set; }

        /// <inheritdoc />
        public Node MountNode => _mountNode!;

        /// <inheritdoc />
        public void Mount(Node node) => _mountNode = node;
    }
}
