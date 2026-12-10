using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace StoneEngine.Components
{
    /// <summary>
    /// <b>计时器事件回调特性</b>：标注「可被编辑器纳入 <see cref="Timer"/> 回调清单」的方法。
    /// <para>
    /// 与 <see cref="StoneEngine.Core.EventCallbackAttribute"/>（动画事件通道）平行的<b>第二条通道</b>：
    /// 签名固定为 <c>void(object? sender, TickEventArgs e)</c> —— 即 .NET 事件处理器形状，
    /// 供 <c>Timer.Tick</c> 直接派发（sender = 触发事件的计时器实例，e = 本次触发的次数/溢出/间隔）。
    /// </para>
    /// <para>
    /// <b>为什么不用 <c>[EventCallback]</c></b>：那条通道的形参白名单是
    /// <c>0 或 1 个</c> 参数（int/float/string/Node/AnimationEvent），装不下 <c>(sender, e)</c> 两参；
    /// 强行扩展会把 Tick 回调混进动画事件下拉（动画事件无法提供 <see cref="TickEventArgs"/>）。
    /// </para>
    /// <para>
    /// <b>为什么定义在 Components</b>：与 <see cref="TickEventArgs"/> 同程序集 ——
    /// 特性与它要校验的参数类型同源；Core 是最内层（不引用 Components）放不了。
    /// 脚本程序集经白名单（<c>StoneEngine.*</c>）可直接引用本特性。
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
    public sealed class TimerEventCallbackAttribute : Attribute
    {
        /// <summary>清单中的显示名（缺省用方法名）。</summary>
        public string? Label { get; set; }

        /// <summary>用途说明（清单悬停提示）。</summary>
        public string? Description { get; set; }
    }

    /// <summary>
    /// <b>[TimerEventCallback] 的签名规则与检索</b>（纯反射、无副作用，可控制台自检）。
    /// <para>
    /// <b>规则单一来源</b>：编辑器校验（方法名是否存在）、运行期派发（查找 + 参数物化）、
    /// ConsoleVerify 断言三处共用本类 —— 避免「面板能选、运行期却找不到」的分叉。
    /// </para>
    /// <para>
    /// 规则本身定义在 Components（与 <see cref="TickEventArgs"/> 同源），
    /// 因此 <c>SceneAssets</c>（清单收集/派发）与编辑器都能引用，且不破坏依赖方向。
    /// </para>
    /// </summary>
    public static class TimerEventCallbackReflection
    {
        /// <summary>合规签名的文本说明（编辑器提示 / 报错文案用）。</summary>
        public const string SignatureText = "void(object? sender, TickEventArgs e)";

        /// <summary>
        /// 合规判定：<b>必须带 <c>[TimerEventCallback]</c></b> + <b>实例</b>方法 + 非静态/特殊名/抽象/泛型
        /// + 返回 <c>void</c> + 恰好 2 参且为 <c>(object? sender, TickEventArgs e)</c>。
        /// <para>
        /// ★ <b>访问修饰符不限</b>：<c>public / private / protected / internal</c> 均可 ——
        ///   标注即"我要它作为计时器回调"的显式意图，可见性是封装选择，不应影响能否被派发
        ///   （与 <c>[EventCallback]</c> 通道的 public 要求不同，那条通道的历史约定不沿用到这里）。
        ///   反射 <c>Invoke</c> 对非公开方法同样可用。
        /// </para>
        /// <para>
        /// ★ <c>object?</c> 与 <c>object</c> 在运行时是同一类型（可空注解不可反射），
        /// 故二者都合规；<b>严格匹配</b> <see cref="TickEventArgs"/>（不接受派生、不做隐式转换）。
        /// </para>
        /// </summary>
        public static bool IsTimerCallbackMethod(MethodInfo? method)
        {
            if (method == null) return false;
            if (method.IsStatic || method.IsSpecialName || method.IsAbstract
                || method.ContainsGenericParameters) return false;

            if (method.GetCustomAttribute<TimerEventCallbackAttribute>() == null) return false;

            if (method.ReturnType != typeof(void)) return false;

            // ★ 排除基类噪声：object 的 GetType/ToString 等（0 参，靠参数数量已可过滤，此处双保险）
            var declaring = method.DeclaringType;
            if (declaring == null || declaring == typeof(object)) return false;

            var ps = method.GetParameters();
            if (ps.Length != 2) return false;
            if (ps[0].ParameterType != typeof(object)) return false;
            if (ps[1].ParameterType != typeof(TickEventArgs)) return false;
            return true;
        }

        /// <summary>
        /// 枚举某类型上的全部合规计时器回调方法（供编辑器清单与自检）。
        /// <para>
        /// ★ <c>NonPublic</c> 必带：访问修饰符不限（见 <see cref="IsTimerCallbackMethod"/>）。
        /// <c>FlattenHierarchy</c> 让基类 <c>protected</c> 成员也进清单；基类 <c>private</c> 不参与
        /// （那是 .NET 反射语义，且派发目标的实例方法查找本就不含基类私有）。
        /// </para>
        /// </summary>
        public static IEnumerable<MethodInfo> EnumerateTimerCallbackMethods(Type type)
            => type == null
                ? Enumerable.Empty<MethodInfo>()
                : type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                  | BindingFlags.Instance | BindingFlags.FlattenHierarchy)
                      .Where(IsTimerCallbackMethod);

        /// <summary>
        /// <b>参数物化（纯函数，可自检）</b>：按固定签名构造 <c>(sender, e)</c> 实参数组。
        /// 形参类型不符时返回错误（不抛）。
        /// </summary>
        public static bool BuildArguments(MethodInfo method, object? sender, TickEventArgs e,
            out object?[]? args, out string? error)
        {
            args = null;
            error = null;
            if (method == null) { error = "方法为空"; return false; }

            var ps = method.GetParameters();
            if (ps.Length != 2)
            {
                error = $"方法「{method.Name}」参数个数为 {ps.Length}（计时器回调要求 2 个：{SignatureText}）";
                return false;
            }
            if (ps[0].ParameterType != typeof(object))
            {
                error = $"方法「{method.Name}」首参类型 {ps[0].ParameterType.Name} 应为 object（sender）";
                return false;
            }
            if (ps[1].ParameterType != typeof(TickEventArgs))
            {
                error = $"方法「{method.Name}」次参类型 {ps[1].ParameterType.Name} 应为 TickEventArgs";
                return false;
            }

            args = new object?[] { sender, e };
            return true;
        }
    }
}
