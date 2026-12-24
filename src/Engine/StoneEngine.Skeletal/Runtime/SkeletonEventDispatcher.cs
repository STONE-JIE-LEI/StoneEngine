using System;
using System.Collections.Generic;
using System.Reflection;
using StoneEngine.Animation;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.SceneAssets;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 骨骼事件反射派发器（25A §4.5 冻结契约；不改现有反射/不新增 payload 类型）：
    /// 事件名=目标 [EventCallback] 方法名（Ordinal）；按唯一非默认字段决定参数种类；
    /// 兼容 0 参 / int / float / string / Node / AnimationEvent 单参回调。
    /// 每事件每次重新解析（热重载安全，不缓存 MethodInfo/实例）；告警按事件名去重；反射派发有分配（事件帧不纳入 0 B/frame）。
    /// <para>用法（由 SkeletonRenderer 集成方在 Update 末尾调用）：
    /// <c>dispatcher.Drain(MountNode, state.Events);</c> 或逐条 <c>dispatcher.Dispatch(node, in evt)</c>。</para>
    /// </summary>
    public sealed class SkeletonEventDispatcher
    {
        private static readonly SkeletonEventDispatcher Shared = new SkeletonEventDispatcher();

        private readonly HashSet<string> _warnedFind = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _warnedArgs = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _warnedInvoke = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>静态便捷入口（共享告警去重集；与实例方法等价）。</summary>
        public static void DispatchOnce(Node? node, in SkeletonEvent evt) => Shared.Dispatch(node, in evt);

        /// <summary>把队列内全部事件派发后清空队列；返回派发的事件条数（无论是否命中方法）。</summary>
        public int Drain(Node? node, SkeletonEventQueue? queue)
        {
            if (queue == null) return 0;
            int count = queue.Count;
            for (int i = 0; i < count; i++)
            {
                SkeletonEvent evt = queue[i];
                Dispatch(node, in evt);
            }
            queue.Clear();
            return count;
        }

        /// <summary>派发一条事件到 node 上的 [EventCallback] 方法。</summary>
        public void Dispatch(Node? node, in SkeletonEvent evt)
        {
            if (node == null)
            {
                if (_warnedFind.Add(evt.Name)) DebugLog.Warn("[骨骼事件] 事件「" + evt.Name + "」无挂载节点，无法派发（后续同类静默）。");
                return;
            }

            ScriptEventArgumentKind actual = evt.ArgumentKind;
            string? error = null;
            int mode = 0;

            bool found = ScriptEventMethodReflection.TryFindMethod(node, evt.Name, actual,
                out MethodInfo? method, out object? instance, out error);

            if (!found)
            {
                // M(AnimationEvent) 可接收任意载荷种类的事件（payload.ArgumentKind = 实际种类）。
                found = ScriptEventMethodReflection.TryFindMethod(node, evt.Name, ScriptEventArgumentKind.AnimationEvent,
                    out method, out instance, out error);
                if (found) mode = 1;
            }
            if (!found && actual == ScriptEventArgumentKind.None)
            {
                // 无载荷事件也可匹配 M(Node)（注入挂载节点）。
                found = ScriptEventMethodReflection.TryFindMethod(node, evt.Name, ScriptEventArgumentKind.Node,
                    out method, out instance, out error);
                if (found) mode = 2;
            }

            if (!found || method == null)
            {
                if (_warnedFind.Add(evt.Name))
                    DebugLog.Warn("[骨骼事件] " + (error ?? ("节点上未找到匹配的回调方法「" + evt.Name + "」")) + "（后续同类静默）");
                return;
            }

            object?[]? args;
            if (mode == 1)
            {
                args = new object?[] { evt.ToAnimationEvent() };
            }
            else if (mode == 2)
            {
                args = new object?[] { node };
            }
            else
            {
                AnimationEvent payload = evt.ToAnimationEvent();
                if (!ScriptEventMethodReflection.BuildArguments(method, in payload, node, out args, out error))
                {
                    if (_warnedArgs.Add(evt.Name))
                        DebugLog.Warn("[骨骼事件] " + (error ?? "事件参数物化失败") + "（后续同类静默）");
                    return;
                }
                args ??= Array.Empty<object?>();
            }

            try
            {
                method.Invoke(instance, args);
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                if (_warnedInvoke.Add(evt.Name))
                    DebugLog.Error("[骨骼事件] 调用「" + evt.Name + "」失败（" + inner.GetType().Name + ": " + inner.Message + "）（后续同类静默）");
            }
        }
    }
}
