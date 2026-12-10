using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// <b>事件回调特性</b>：标注「可被编辑器纳入事件回调清单」的方法
    /// （动画事件 AnimationEvent / 计时器回调等时间点触发的回调）。
    /// <para>
    /// <b>只有带本特性的方法才会被编辑器检索</b>（显式标注 = 意图明确，避免把类的全部 public 方法
    /// 混入回调清单）。适用对象：<b>任意支持事件回调的组件 / 功能对象</b>——
    /// 引擎组件（如 <c>Timer</c>）、脚本类（<c>ScriptBehaviour</c> 派生）、其它功能对象均可标注。
    /// </para>
    /// <para>
    /// 合规签名（编辑器检索规则）：<c>public</c> 实例方法、非静态/非泛型，<b>参数 0 或 1 个</b>，
    /// 参数类型只能是 <c>int / float / string / Node / AnimationEvent</c>
    /// （脚本侧对应门面类型 <c>ScriptNode</c> / <c>ScriptAnimationEvent</c>）。
    /// </para>
    /// <para>
    /// <b>为什么定义在 Core</b>：Core 是最内层程序集——引擎侧组件（StoneEngine 程序集）
    /// 与脚本程序集都能引用；脚本侧经 <c>ScriptCompiler</c> 引用白名单显式放行 Core 后即可标注。
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class EventCallbackAttribute : Attribute
    {
        /// <summary>清单中的显示名（缺省用方法名）。</summary>
        public string? Label { get; set; }

        /// <summary>用途说明（清单悬停提示）。</summary>
        public string? Description { get; set; }
    }
}
