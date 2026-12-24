using System;
using System.Collections.Generic;
using System.Reflection;
using StoneEngine.Animation;
using StoneEngine.GUI;
using StoneEngine.Nodes;
using StoneEngine.Script;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 控件事件 → 脚本/组件 <c>[EventCallback]</c> 方法的运行时桥。
    /// <para>
    /// <c>.gui</c> 里只存方法名；本类在事件发生点用 <see cref="ScriptEventMethodReflection"/> 重新解析目标
    /// （脚本热重载后仍生效），支持无参与 <c>(Node)</c> 两种签名，<c>Node</c> 参数注入 GUIDesktop 节点。
    /// </para>
    /// <para>
    /// ★ 模块归属：本文件原在 <c>StoneEngine.SceneAssets</c>，现迁入可选模块 <c>StoneEngine.GUI</c>
    /// （保留原 namespace 以兼容 Editor / ConsoleVerify 调用点）。安装入口由
    /// <c>GuiEngineModule</c> 的 <c>[ModuleInitializer]</c> 负责：GUI 模块程序集被加载时即把本桥
    /// 装进 <see cref="UIDesktop.DefaultEventDispatcher"/>；SceneAssets 不再引用 GUI。
    /// </para>
    /// </summary>
    public sealed class GuiEventBridge : IGuiEventDispatcher
    {
        private enum InvokeStatus { NotFound, Success, Failed }

        /// <summary>反射调用异常取真实内层异常（TargetInvocationException 只是包装）；供日志可诊断。</summary>
        private static Exception Unwrap(Exception ex) => ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;

        /// <inheritdoc/>
        public void Dispatch(Node? owner, string methodName)
        {
            if (string.IsNullOrWhiteSpace(methodName)) return;
            if (owner == null)
            {
                StoneEngine.Core.DebugLog.Warn($"[GUI] 控件事件回调「{methodName}」没有宿主节点（UIDesktop 未挂载）。");
                return;
            }
            // 2026-12-23：区分「没找到」与「找到了但执行抛异常」。旧实现 TryInvoke 两者都返回 false：
            // 回调已命中并抛 TargetInvocationException 后仍继续回退搜索，最终多打一条误导性的“回调未找到”。
            // 现在一旦命中并执行失败（Failed）立即停止回退，只保留真实异常。
            InvokeStatus r = TryInvoke(owner, methodName, ScriptEventArgumentKind.Node, owner);
            if (r == InvokeStatus.Success) return;
            if (r == InvokeStatus.Failed) return;
            r = TryInvoke(owner, methodName, ScriptEventArgumentKind.None, null);
            if (r == InvokeStatus.Success) return;
            if (r == InvokeStatus.Failed) return;

            // 回退：GUIDesktop 节点自身只接受 UIDesktop 组件，UI 控制器脚本通常挂在别的节点上。
            // 在所属场景内查找同名 [EventCallback]（Node 参数注入 GUIDesktop 节点）。
            if (owner.OwnerScene is { } scene)
            {
                foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
                {
                    if (ReferenceEquals(node, owner)) continue;
                    r = TryInvoke(node, methodName, ScriptEventArgumentKind.Node, owner);
                    if (r == InvokeStatus.Success) return;
                    if (r == InvokeStatus.Failed) return;
                    r = TryInvoke(node, methodName, ScriptEventArgumentKind.None, null);
                    if (r == InvokeStatus.Success) return;
                    if (r == InvokeStatus.Failed) return;
                }
            }
            // ③ 全局脚本实例（ScriptHost 持有并驱动，无需节点；属于"已存在的实例"，不是按类型凭空创建）
            //    ★ ScriptBehaviour 派生类不在这一步：它必须显式用 ScriptComponent 挂到节点，
            //      由上面的节点/场景实例查找命中（方案 B：回调目标必须是已存在、有身份的实例）。
            foreach (var kind in new[] { ScriptEventArgumentKind.Node, ScriptEventArgumentKind.None })
            {
                object? arg = kind == ScriptEventArgumentKind.Node ? owner : null;
                if (TryInvokeOnGlobalScriptInstances(Scripts.GlobalScripts, methodName, kind, arg, out bool failed)) return;
                if (failed) return;
            }

            StoneEngine.Core.DebugLog.Warn(
                $"[GUI] 控件事件回调未找到：{methodName}（节点 {owner.Name}、场景内其它节点、全局脚本实例均已检索；" +
                "ScriptBehaviour 脚本类需先用 ScriptComponent 挂到场景节点，或改用 Script 派生的全局脚本）");
            if (owner.OwnerScene is { } debugScene)
            {
                var scriptNodes = new System.Collections.Generic.List<string>();
                foreach (Node node in Scene.EnumerateAllNodesRecursive(debugScene))
                {
                    string types = string.Join(",", node.Components.GetAll<StoneEngine.Script.API.ScriptComponent>()
                        .Select(c => c.ScriptTypeFullName));
                    if (types.Length > 0) scriptNodes.Add($"{node.Name}:{types}");
                }
                StoneEngine.Core.DebugLog.Warn("[GUI] 场景脚本节点：" +
                    (scriptNodes.Count == 0 ? "（无）" : string.Join(" | ", scriptNodes)));
            }
        }

        private static InvokeStatus TryInvoke(Node owner, string methodName, ScriptEventArgumentKind kind, object? argument)
        {
            if (!ScriptEventMethodReflection.TryFindMethod(owner, methodName, kind,
                    out MethodInfo? method, out object? instance, out _) || method == null)
            {
                return InvokeStatus.NotFound;
            }
            try
            {
                object?[]? args = method.GetParameters().Length == 1 ? new[] { argument } : null;
                method.Invoke(instance, args);
                StoneEngine.Core.DebugLog.Info($"[GUI] 控件事件 {method.Name} 已执行（节点 {owner.Name}）");
                return InvokeStatus.Success;
            }
            catch (Exception ex)
            {
                Exception inner = Unwrap(ex);
                StoneEngine.Core.DebugLog.Warn(
                    $"[GUI] 控件事件回调执行失败：{method.Name}（节点 {owner.Name}） — {inner.GetType().Name}: {inner.Message}");
                return InvokeStatus.Failed;
            }
        }

        /// <summary>
        /// 在<b>全局脚本实例</b>上派发 GUI 事件（纯函数，可无头验证）。
        /// <para>实例来自 <see cref="Scripts.GlobalScripts"/>，由 ScriptHost 创建并驱动、不需要宿主节点；
        /// 这里只按"方法名 + 参数种类"匹配 <c>[EventCallback]</c> 并调用，
        /// <b>绝不按类型凭空创建实例</b>。</para>
        /// </summary>
        /// <param name="instances">全局脚本实例集合。</param>
        /// <param name="methodName">事件方法名。</param>
        /// <param name="kind">参数种类。</param>
        /// <param name="argument">Node 参时注入 GUIDesktop 节点；无参时为 null。</param>
        /// <returns>是否成功派发。</returns>
        public static bool TryInvokeOnGlobalScriptInstances(IEnumerable<object>? instances,
            string methodName, ScriptEventArgumentKind kind, object? argument)
            => TryInvokeOnGlobalScriptInstances(instances, methodName, kind, argument, out _);

        /// <summary>带「执行失败」区分的内部版本：命中方法但反射调用抛错时 failed=true（调用方不得再回退“未找到”）。</summary>
        internal static bool TryInvokeOnGlobalScriptInstances(IEnumerable<object>? instances,
            string methodName, ScriptEventArgumentKind kind, object? argument, out bool failed)
        {
            failed = false;
            if (instances == null || string.IsNullOrEmpty(methodName)) return false;
            foreach (var instance in instances)
            {
                if (instance == null) continue;
                if (!ScriptEventMethodReflection.TryFindMethodOnInstance(instance, methodName, kind, out var method)
                    || method == null) continue;
                try
                {
                    method.Invoke(instance, method.GetParameters().Length == 1 ? new[] { argument } : null);
                    StoneEngine.Core.DebugLog.Info(
                        $"[GUI] 控件事件 {method.Name} 已执行（全局脚本 {instance.GetType().FullName}）");
                    return true;
                }
                catch (Exception ex)
                {
                    Exception inner = Unwrap(ex);
                    failed = true;
                    StoneEngine.Core.DebugLog.Warn(
                        $"[GUI] 控件事件回调执行失败：{method.Name}（全局脚本 {instance.GetType().FullName}） — {inner.GetType().Name}: {inner.Message}");
                    return false;
                }
            }
            return false;
        }
    }
}
