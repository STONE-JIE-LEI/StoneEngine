namespace StoneEngine.Core
{
    public enum TimeScaleMode
    {
        /// <summary>
        /// 累乘模式：自身缩放影响自身和子节点（默认）
        /// </summary>
        Multiply,
        /// <summary>
        /// 自用模式：自身缩放只影响自身，子节点继承父级原始时间
        /// </summary>
        SelfOnly,
        /// <summary>
        /// 覆盖模式：自身缩放作为子节点的新基准，子节点在此基础上继续累积
        /// </summary>
        Override,
        /// <summary>
        /// 绝对模式：忽略所有父级缩放，自身缩放也不生效（使用引擎原始时间）
        /// </summary>
        Absolute
    }

    public interface ITimeScaling
    {
        /// <summary>
        /// 时间缩放模式
        /// </summary>
        TimeScaleMode TimeScaleMode { get; set; }

        /// <summary>
        /// 本地时间缩放系数 (默认1.0)
        /// </summary>
        float TimeScale { get; set; }

        /// <summary>
        /// 缩放系数改变时的回调
        /// </summary>
        event EventHandler<EventArgs> TimeScaleChanged;

        /// <summary>
        /// 时间缩放模式改变时得到回调
        /// </summary>
        event EventHandler<EventArgs> TimeScaleModeChanged;
    }
}
