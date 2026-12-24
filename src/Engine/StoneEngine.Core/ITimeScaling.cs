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

    /// <summary>
    /// 时间缩放感知接口：由节点更新链在每帧调用组件的 Update 之前通知其累计有效时间缩放，
    /// 供「本地时间轴」与引擎 GameTime 解耦的对象（视频/音频播放器等）同步速度。
    /// <para>
    /// 有效值 = 应用到本节点 <see cref="GameTime.ElapsedGameTime"/> 的整体因子，包含场景/子场景 TimeScale
    /// 与祖先节点到本节点的 TimeScale/TimeScaleMode 累计；1 表示实时，0 表示冻结，大于 1 表示快进。
    /// 组件应在收到非正因子的那一帧暂停本地时间轴（音频设备不随 GameTime 自动变速）。
    /// </para>
    /// </summary>
    public interface ITimeScaleAware
    {
        /// <summary>更新链通知本帧的累计有效时间缩放（相对引擎原始时间）。</summary>
        void OnEffectiveTimeScale(float effectiveTimeScale);
    }
}
