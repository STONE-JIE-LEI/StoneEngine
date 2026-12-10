using Microsoft.Xna.Framework;
using StoneEngine.Nodes;

namespace StoneEngine.Triggers
{
    /// <summary>
    /// 触发器相位（目标相对触发区域的状态变化）。
    /// </summary>
    /// <remarks>
    /// 相位由 <see cref="TriggerSystem"/> 基于相邻两帧的活跃对集合推导：新进入为
    /// <see cref="Enter"/>，持续在区为 <see cref="Stay"/>，离开区域为 <see cref="Exit"/>。
    /// </remarks>
    public enum TriggerPhase
    {
        /// <summary>目标本帧新进入触发区域（上一帧不在，本帧在）。</summary>
        Enter,
        /// <summary>目标连续停留在区域内（上一帧与本帧都在）。</summary>
        Stay,
        /// <summary>目标本帧离开触发区域（上一帧在，本帧不在）。</summary>
        Exit
    }

    /// <summary>
    /// 触发器事件数据（引擎层，强类型）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 由 <see cref="Trigger"/> 在相位变化时产生，通过 <see cref="Trigger.OnEnter"/> /
    /// <see cref="Trigger.OnStay"/> / <see cref="Trigger.OnExit"/> 暴露给 C# 游戏侧；
    /// 脚本侧由桥接层订阅后转成脚本 <c>IEvent</c> 经脚本事件分发器（ScriptEventDispatcher）广播。
    /// </para>
    /// <para>
    /// 本类型**不**实现脚本 <c>IEvent</c>，以保持 <c>StoneEngine.Triggers</c> 模块对
    /// <c>StoneEngine.Script</c> 模块零依赖（避免循环依赖）。
    /// </para>
    /// </remarks>
    public sealed class TriggerEventArgs
    {
        /// <summary>
        /// 获取发生事件的触发器组件。
        /// </summary>
        /// <value>触发本次事件的 <see cref="Trigger"/> 实例。</value>
        public Trigger Trigger { get; }

        /// <summary>
        /// 获取进入 / 离开 / 停留的目标节点（被检测方）。
        /// </summary>
        /// <value>被该触发器检测到的节点。</value>
        public Node Other { get; }

        /// <summary>
        /// 获取事件相位。
        /// </summary>
        /// <value>本次事件对应的 <see cref="TriggerPhase"/>。</value>
        public TriggerPhase Phase { get; }

        /// <summary>
        /// 获取接触中心（世界坐标，单位像素）。
        /// </summary>
        /// <value>
        /// 触发点：对于「目标视为点」的检测，即目标节点的世界位置；
        /// 对于形状间检测，为两形状世界多边形中心的中点（经由 <see cref="TriggerShapeHelper.ContactCenter"/>）。
        /// </value>
        public Vector2 ContactPoint { get; }

        /// <summary>
        /// 构造触发器事件数据。
        /// </summary>
        /// <param name="trigger">发生事件的触发器组件。</param>
        /// <param name="other">被检测的目标节点。</param>
        /// <param name="phase">本次事件相位。</param>
        /// <param name="contactPoint">接触中心（世界坐标）。</param>
        public TriggerEventArgs(Trigger trigger, Node other, TriggerPhase phase, Vector2 contactPoint)
        {
            Trigger = trigger;
            Other = other;
            Phase = phase;
            ContactPoint = contactPoint;
        }
    }
}
