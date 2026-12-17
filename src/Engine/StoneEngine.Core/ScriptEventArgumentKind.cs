using System;

// ★ 模块解耦迁移说明（task-7）：
// 本文件里的两个类型原本在 StoneEngine.Animation 程序集（ScriptEventArgumentKind.cs / AnimationClip.cs）。
// 为了让 SceneAssets 不再引用 Animation 程序集（可选模块），同时让「事件回调反射」
// （ScriptEventMethodReflection）能继续识别 AnimationEvent 形参，这里把它们下沉到 Core。
//
// 命名空间有意**保留 StoneEngine.Animation**：Editor 的 AnimEditorPanel / EditorApp.SelfCheck、
// 以及 Animation 项目自身的既有 using / 全名引用无需任何改动即可继续编译。
// 后续若统一命名空间（例如改为 StoneEngine.Core），只需同步更新 Editor 中少量 using。
namespace StoneEngine.Animation
{
    /// <summary>
    /// 事件回调 payload 的通用契约（task-7）：
    /// 让 SceneAssets 的 <c>ScriptEventMethodReflection.BuildArguments</c> 以泛型 + 本接口读取
    /// <see cref="ArgumentKind"/> / <see cref="Argument"/>，而**不必在编译期引用具体 AnimationEvent 类型**。
    /// <para>AnimationEvent 实现本接口；未来其它模块的时间点事件 payload 也可复用同一反射通道。</para>
    /// </summary>
    public interface IScriptEventPayload
    {
        /// <summary>参数种类；决定回调方法应接收何种实参。</summary>
        ScriptEventArgumentKind ArgumentKind { get; }

        /// <summary>可编辑参数值（Int/Float/String）；Node/AnimationEvent 类运行时注入时为 null。</summary>
        object? Argument { get; }
    }

    /// <summary>
    /// <b>事件回调的参数种类</b>（对标 Unity AnimationEvent 的参数类型白名单）。
    /// <para>
    /// 事件方法签名限 0 或 1 个参数，参数类型只能是：
    /// <c>int / float / string / Node / AnimationEvent</c>。
    /// Int/Float/String 携带可编辑值；Node / AnimationEvent 为运行时注入。
    /// </para>
    /// <para>
    /// 除了动画事件，GUI 控件事件（Node/None）、Trigger 回调（Node/None）与计时器 Tick
    /// （<see cref="TimerTick"/>）也复用本枚举做方法签名匹配。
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

        /// <summary>Node 参数——运行时注入「挂载节点」。</summary>
        Node,

        /// <summary>AnimationEvent 参数——运行时注入事件自身。</summary>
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

    /// <summary>
    /// 动画事件：在 Clip 的指定时间点触发的命名事件。
    /// 用于在动画播放过程中触发音效、特效、逻辑回调等。
    /// <para>
    /// <see cref="Name"/> 语义为<b>目标方法名</b>（Unity 式：触发时在挂载节点上按名查找脚本方法）；
    /// <see cref="ArgumentKind"/> + <see cref="Argument"/> 为可编辑参数
    /// （Int/Float/String 携带值；Node/AnimationEvent 为运行时注入，Argument 为 null）。
    /// </para>
    /// <para>
    /// ★ 与 <see cref="ScriptEventArgumentKind"/> 一起放在 Core（命名空间保留 StoneEngine.Animation），
    /// 使 SceneAssets 的事件回调反射不再需要编译期引用 Animation 可选模块。
    /// </para>
    /// </summary>
    public readonly struct AnimationEvent : IScriptEventPayload
    {
        /// <summary>事件触发的时间点（秒，相对 Clip 起点的绝对时间，不受循环模式影响）。</summary>
        public readonly float Time;

        /// <summary>事件名称 / 目标方法名，由调用方自行约定含义。</summary>
        public readonly string Name;

        /// <summary>可选用户数据，便于在事件回调中携带上下文（旧字段，语义不变）。</summary>
        public readonly object? Payload;

        /// <summary>参数种类（<see cref="ScriptEventArgumentKind.None"/> = 无参方法）。</summary>
        public readonly ScriptEventArgumentKind ArgumentKind;

        /// <summary>
        /// 参数值（Int → 装箱 int / Float → float / String → string；
        /// <b>Node 与 AnimationEvent 为运行时注入</b>，此处恒为 null）。
        /// </summary>
        public readonly object? Argument;

        ScriptEventArgumentKind IScriptEventPayload.ArgumentKind => ArgumentKind;

        object? IScriptEventPayload.Argument => Argument;

        public AnimationEvent(float time, string name, object? payload = null)
        {
            if (time < 0f)
                throw new ArgumentException($"Invalid event time '{time}': time must be >= 0.", nameof(time));
            Time = time;
            Name = name ?? string.Empty;
            Payload = payload;
            ArgumentKind = ScriptEventArgumentKind.None;
            Argument = null;
        }

        /// <summary>带参数种类的事件（.anim 数据层使用；向后兼容旧 ctor）。</summary>
        public AnimationEvent(float time, string name, ScriptEventArgumentKind kind, object? argument)
        {
            if (time < 0f)
                throw new ArgumentException($"Invalid event time '{time}': time must be >= 0.", nameof(time));
            Time = time;
            Name = name ?? string.Empty;
            Payload = null;
            ArgumentKind = kind;
            Argument = argument;
        }

        public override string ToString() => ArgumentKind == ScriptEventArgumentKind.None
            ? $"Event({Name}@{Time:F3}s)"
            : $"Event({Name}@{Time:F3}s, {ArgumentKind}={Argument})";
    }
}
