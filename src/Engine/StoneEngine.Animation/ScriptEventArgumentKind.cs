namespace StoneEngine.Animation
{
    /// <summary>
    /// <b>动画事件的参数种类</b>（对标 Unity AnimationEvent 的参数类型白名单）。
    /// <para>
    /// 事件方法签名限 0 或 1 个参数，参数类型只能是：
    /// <c>int / float / string / Node / AnimationEvent</c>。
    /// 其中脚本可见的 Node / AnimationEvent 为门面类型
    /// （<c>ScriptNode</c> / <c>ScriptAnimationEvent</c>——脚本沙箱只引用门面程序集）；
    /// 二者为<b>运行时注入</b>（无可编辑值），其余三类携带可编辑值。
    /// </para>
    /// </summary>
    public enum ScriptEventArgumentKind
    {
        /// <summary>无参数（形参数量 0）。</summary>
        None,

        /// <summary>int 参数（事件存值）。</summary>
        Int,

        /// <summary>float 参数（事件存值）。</summary>
        Float,

        /// <summary>string 参数（事件存值）。</summary>
        String,

        /// <summary>Node 参数——运行时注入「挂载动画的节点」（门面 <c>ScriptNode</c>）。</summary>
        Node,

        /// <summary>AnimationEvent 参数——运行时注入事件自身（门面 <c>ScriptAnimationEvent</c>）。</summary>
        AnimationEvent,

        /// <summary>
        /// <b>计时器 Tick 回调</b>（<c>[TimerEventCallback]</c> 通道专用）：签名固定
        /// <c>void(object? sender, TickEventArgs e)</c>（访问修饰符不限）。
        /// <para>
        /// ★ 本成员<b>不参与动画事件</b>：动画清单只收集带 <c>[EventCallback]</c> 的方法（0/1 参），
        /// 计时器回调是 2 参且带另一种特性，两条通道天然隔离；列在此处只是为了复用
        /// <c>EventMethodOption</c> 的展示约定（<c>Label：Description</c>）。
        /// </para>
        /// </summary>
        TimerTick,
    }
}
