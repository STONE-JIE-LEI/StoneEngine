using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using StoneEngine;
using StoneEngine.Animation;
using StoneEngine.Nodes;
using StoneEngine.Triggers;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 把 Trigger 的 Enter/Stay/Exit 字符串回调绑定到节点上的 <c>[EventCallback]</c> 方法。
    /// <para>
    /// 场景里只保存方法名（<see cref="Trigger.EnterCallback"/> 等）；C# delegate 永不序列化。
    /// 运行时在事件发生点重新解析目标方法，因此脚本热重载后仍能找到新方法。
    /// </para>
    /// <para>
    /// ★ task-7 模块解耦：本文件从 <c>StoneEngine.SceneAssets</c> 迁入 <c>StoneEngine.Triggers</c>
    /// （保留原 namespace）；<c>SceneBuilder</c> 不再在 BuildNode 里直接 Attach，
    /// 改由 Triggers 模块的 <c>IEngineModule.OnSceneInitialized</c> 调用 <see cref="Bind"/> 统一挂接。
    /// </para>
    /// </summary>
    public static class TriggerCallbackBinding
    {
        private static readonly ConditionalWeakTable<Trigger, object> Attached = new();

        /// <summary>
        /// 为场景内全部 <see cref="Trigger"/> 挂接 Enter/Stay/Exit 回调桥（幂等；场景装配完成后由模块 hook 调用）。
        /// </summary>
        /// <param name="game">宿主游戏（保留参数以与其它模块 binder 的 Bind 签名一致；本方法暂不使用）。</param>
        /// <param name="scene">目标场景（null 时静默返回）。</param>
        /// <param name="warnings">告警收集（保留参数以与其它 binder 一致；当前无告警产出）。</param>
        public static void Bind(EngineGame? game, Scene? scene, List<string>? warnings = null)
        {
            if (scene == null) return;
            foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
            {
                Trigger? trigger = node.GetComponent<Trigger>();
                if (trigger != null) Attach(trigger);
            }
        }

        /// <summary>为场景构建出的 Trigger 挂接回调桥（每个实例只挂一次）。</summary>
        public static void Attach(Trigger trigger)
        {
            if (trigger == null) return;
            if (Attached.TryGetValue(trigger, out _)) return;
            Attached.Add(trigger, new object());

            trigger.OnEnter += e => Invoke(trigger, trigger.EnterCallback, e.Other);
            trigger.OnStay += e => Invoke(trigger, trigger.StayCallback, e.Other);
            trigger.OnExit += e => Invoke(trigger, trigger.ExitCallback, e.Other);
        }

        private static void Invoke(Trigger trigger, string? callback, Node other)
        {
            if (string.IsNullOrWhiteSpace(callback)) return;
            if (TryInvoke(trigger.MountNode, callback, other, out _)) return;
            if (!ReferenceEquals(other, trigger.MountNode)
                && TryInvoke(other, callback, other, out _)) return;

            System.Diagnostics.Debug.WriteLine(
                $"[Trigger] 回调未找到：{callback}（触发节点 {trigger.MountNode?.Name ?? "<未挂载>"}，" +
                $"目标 {other?.Name ?? "<null>"}）");
        }

        private static bool TryInvoke(Node? node, string callback, Node other, out string? error)
        {
            error = null;
            if (node == null) return false;

            // 允许 (Node) 或无参签名；先按 Node 查，再按无参查。
            if (ScriptEventMethodReflection.TryFindMethod(node, callback,
                    ScriptEventArgumentKind.Node, out MethodInfo? method, out object? instance, out error)
                && method != null)
            {
                return InvokeMethod(method, instance, other, out error);
            }

            if (ScriptEventMethodReflection.TryFindMethod(node, callback,
                    ScriptEventArgumentKind.None, out method, out instance, out error)
                && method != null)
            {
                return InvokeMethod(method, instance, null, out error);
            }

            return false;
        }

        private static bool InvokeMethod(MethodInfo method, object? instance, Node? other, out string? error)
        {
            error = null;
            try
            {
                var parameters = method.GetParameters();
                object?[]? args = parameters.Length == 1 ? new object?[] { other } : null;
                method.Invoke(instance, args);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                System.Diagnostics.Debug.WriteLine($"[Trigger] 回调执行失败：{method.Name} — {ex.Message}");
                return false;
            }
        }
    }
}
