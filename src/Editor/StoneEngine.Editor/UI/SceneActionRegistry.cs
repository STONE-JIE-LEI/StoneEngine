using System;
using System.Collections.Generic;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// <b>编辑功能的分派上下文</b>（编辑器侧唯一传给 handler 的东西）。
    /// </summary>
    /// <param name="App">编辑器应用（提供节点/文档/实况访问）。</param>
    /// <param name="NodeGuid">目标节点 Guid（<b>发起时锁定</b>，避免用户在对话框打开期间改选中导致写错节点）。</param>
    /// <param name="TypeKey">目标组件类型键（<c>type.FullName</c>）。</param>
    /// <param name="Live">实况组件实例（场景未装载时为 null）。</param>
    /// <param name="Info">功能元数据。</param>
    public readonly record struct SceneActionContext(
        EditorApp App,
        Guid NodeGuid,
        string TypeKey,
        object? Live,
        SceneActionInfo Info);

    /// <summary>
    /// <b>编辑功能处理器</b>：把一个 <see cref="SceneActionKind.OpenDialog"/> 动作接到具体的编辑器对话框上。
    /// </summary>
    public interface ISceneActionHandler
    {
        /// <summary>该处理器是否负责此动作（按 <see cref="SceneActionInfo.Name"/> 判定即可）。</summary>
        /// <param name="ctx">分派上下文。</param>
        bool CanHandle(SceneActionContext ctx);

        /// <summary>
        /// 执行（通常是打开对话框）。<b>异常必须吞成 <paramref name="error"/></b>——
        /// 调用发生在 ImGui 帧内，冒泡会崩编辑器。
        /// </summary>
        /// <param name="ctx">分派上下文。</param>
        /// <param name="error">失败原因（成功时为 null）。</param>
        bool Invoke(SceneActionContext ctx, out string? error);
    }

    /// <summary>
    /// <b>编辑功能分派注册表</b>：<c>(组件类型全名, 方法名)</c> → 处理器。
    /// <para>
    /// 分派顺序：① 查注册表 → ② 未命中且 <see cref="SceneActionKind.Invoke"/> → 默认反射执行
    /// → ③ 否则返回明确错误（"未注册处理器"，通常是程序集未加载），<b>不静默</b>。
    /// </para>
    /// </summary>
    public static class SceneActionRegistry
    {
        private static readonly Dictionary<string, ISceneActionHandler> Handlers = new(StringComparer.Ordinal);

        private static readonly string KeyPrefix = "sceneaction:";

        /// <summary>已注册的处理器数量（诊断用）。</summary>
        public static int HandlerCount => Handlers.Count;

        /// <summary>注册 / 覆盖一个处理器。</summary>
        /// <param name="typeFullName">组件类型全名（<c>type.FullName</c>）。</param>
        /// <param name="actionName">方法名（<see cref="SceneActionInfo.Name"/>）。</param>
        /// <param name="handler">处理器（非空）。</param>
        public static void Register(string typeFullName, string actionName, ISceneActionHandler handler)
        {
            if (string.IsNullOrEmpty(typeFullName) || string.IsNullOrEmpty(actionName))
                throw new ArgumentException("注册编辑功能处理器需要组件类型全名与动作方法名");
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            Handlers[KeyPrefix + typeFullName + "." + actionName] = handler;
        }

        /// <summary>是否已注册某个处理器（无窗口可断言）。</summary>
        /// <param name="typeFullName">组件类型全名。</param>
        /// <param name="actionName">方法名。</param>
        public static bool IsRegistered(string typeFullName, string actionName)
            => Handlers.ContainsKey(KeyPrefix + typeFullName + "." + actionName);

        /// <summary>清空全部处理器（自检隔离用；编辑器正常运行期间不应调用）。</summary>
        public static void Clear() => Handlers.Clear();

        /// <summary>
        /// 分派执行一个编辑功能。
        /// </summary>
        /// <param name="ctx">上下文。</param>
        /// <param name="error">失败原因（成功时为 null）。</param>
        /// <returns>成功返回 true。</returns>
        public static bool Dispatch(SceneActionContext ctx, out string? error)
        {
            error = null;
            var info = ctx.Info;
            if (info == null)
            {
                error = "功能信息为空";
                return false;
            }

            if (Handlers.TryGetValue(KeyPrefix + ctx.TypeKey + "." + info.Name, out var handler))
            {
                try
                {
                    if (!handler.CanHandle(ctx))
                    {
                        error = $"「{info.DisplayLabel}」的处理器拒绝处理该动作";
                        return false;
                    }
                    return handler.Invoke(ctx, out error);
                }
                catch (Exception ex)
                {
                    error = $"「{info.DisplayLabel}」处理失败：{ex.GetType().Name}: {ex.Message}";
                    StoneEngine.Core.DebugLog.Error($"[编辑功能] 分派异常：{ctx.TypeKey}.{info.Name}", ex);
                    return false;
                }
            }

            if (info.Kind == SceneActionKind.Invoke)
                return SceneActionReflection.TryInvoke(info, ctx.Live, out error);

            error = $"「{info.DisplayLabel}」是对话框型编辑功能，但没有已注册的处理器（程序集未加载？）";
            return false;
        }
    }
}
