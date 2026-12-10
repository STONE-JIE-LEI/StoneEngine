using System;
using System.Collections.Generic;

namespace StoneEngine.Core
{
    /// <summary>
    /// 一条延迟回填条目（Phase B 执行）。
    /// </summary>
    public readonly struct SaveBackpatch
    {
        /// <summary>登记者标识（参与者的 <see cref="ISaveParticipant.SaveTypeKey"/> 等），用于诊断。</summary>
        public string Owner { get; }

        /// <summary>回填动作。</summary>
        public Action<SaveContext> Action { get; }

        /// <summary>构造条目。</summary>
        /// <param name="owner">登记者标识。</param>
        /// <param name="action">回填动作。</param>
        public SaveBackpatch(string owner, Action<SaveContext> action)
        {
            Owner = owner ?? string.Empty;
            Action = action;
        }
    }

    /// <summary>
    /// 存档运行时上下文。在采集（<see cref="SavePhase.Capturing"/>）、应用
    /// （<see cref="SavePhase.Applying"/>）与回填（<see cref="SavePhase.Backpatching"/>）
    /// 三个阶段传入 <see cref="ISaveParticipant"/>。
    /// <para>
    /// Core 层不引用具体节点/场景类型，故这里以 <see cref="object"/> 暴露宿主对象，
    /// 由参与者在自身模块内转换使用。
    /// </para>
    /// <para>
    /// <b>两阶段回填模型</b>：Phase A 中参与者写入自包含字段；若某个字段是<b>跨对象引用</b>
    /// （例如 Trigger 指向目标节点），则调用 <see cref="DeferBackpatch"/> 登记一个回调，
    /// 待 Phase B 全部实体就绪后由反序列化器统一执行。这样参与者无需关心"引用的目标是否已建好"。
    /// </para>
    /// </summary>
    public sealed class SaveContext
    {
        private readonly Func<Guid, ushort>? _internGuid;
        private readonly Func<Guid, object?>? _resolveNode;
        private readonly Func<Guid, string, object?>? _resolveComponent;
        private readonly List<SaveBackpatch> _backpatches = new();

        /// <summary>构造存档上下文。</summary>
        /// <param name="phase">阶段。</param>
        /// <param name="internGuid">采集阶段：登记 Guid 并返回引用表索引。</param>
        /// <param name="resolveNode">应用阶段：按 Guid 解析已重连节点。</param>
        /// <param name="resolveComponent">应用阶段：按节点 Guid + 类型键解析已重连组件。</param>
        /// <param name="scene">所属场景（object，实际为 Scene；可为 null）。</param>
        public SaveContext(
            SavePhase phase,
            Func<Guid, ushort>? internGuid = null,
            Func<Guid, object?>? resolveNode = null,
            Func<Guid, string, object?>? resolveComponent = null,
            object? scene = null)
        {
            Phase = phase;
            _internGuid = internGuid;
            _resolveNode = resolveNode;
            _resolveComponent = resolveComponent;
            Scene = scene;
        }

        /// <summary>当前阶段。</summary>
        public SavePhase Phase { get; }

        /// <summary>所属场景（object，实际为 Scene；可为 null）。</summary>
        public object? Scene { get; }

        /// <summary>供参与者存放/取回临时回填数据（如延迟创建的物理体）。</summary>
        public IDictionary<string, object?> Scratch { get; } = new Dictionary<string, object?>();

        /// <summary>加载告警收集（缺失资源 / 未知组件 / 版本降级等）。</summary>
        public IList<string> Warnings { get; } = new List<string>();

        /// <summary>已登记的延迟回填条目（按登记顺序，Phase B 依次执行）。</summary>
        public IReadOnlyList<SaveBackpatch> PendingBackpatches => _backpatches;

        /// <summary>尚无实体可解析的引用计数（&gt; 0 表示存档含悬挂引用）。</summary>
        public int UnresolvedReferenceCount { get; private set; }

        /// <summary>采集阶段：为 Guid 分配引用表索引（幂等）。</summary>
        public ushort InternGuid(Guid guid)
        {
            if (_internGuid == null)
                throw new InvalidOperationException("[Save] InternGuid 仅在采集阶段可用。");
            return _internGuid(guid);
        }

        /// <summary>应用阶段：按 Guid 取回已重连的节点（object，实际为 Node）。</summary>
        /// <remarks>解析不到返回 null，不抛异常（悬挂引用由调用方决定如何处理）。</remarks>
        public object? ResolveNode(Guid guid)
        {
            if (_resolveNode == null)
                throw new InvalidOperationException("[Save] ResolveNode 仅在应用阶段可用。");
            return _resolveNode(guid);
        }

        /// <summary>应用阶段：尝试按 Guid 取回节点；成功时 <paramref name="node"/> 非 null。</summary>
        /// <param name="guid">目标节点 Guid。</param>
        /// <param name="node">解析结果（object，实际为 Node）。</param>
        /// <returns>是否解析成功。</returns>
        public bool TryResolveNode(Guid guid, out object? node)
        {
            node = null;
            if (guid == Guid.Empty) return false;
            if (_resolveNode == null)
                throw new InvalidOperationException("[Save] TryResolveNode 仅在应用阶段可用。");
            node = _resolveNode(guid);
            return node != null;
        }

        /// <summary>应用阶段：按节点 Guid + 类型键取回已重连的组件（object，实际为 IComponent）。</summary>
        /// <remarks>引用表已接线但目标不存在时返回 null，不抛异常。</remarks>
        public object? ResolveComponent(Guid nodeGuid, string saveTypeKey)
        {
            if (_resolveComponent == null)
                throw new InvalidOperationException("[Save] ResolveComponent 仅在应用阶段可用。");
            return _resolveComponent(nodeGuid, saveTypeKey);
        }

        /// <summary>
        /// 登记一个延迟回填动作，在 Phase B（全部实体就绪后）执行。
        /// </summary>
        /// <param name="owner">登记者标识，用于诊断。</param>
        /// <param name="action">回填动作；参数为 Phase B 的上下文（阶段为 <see cref="SavePhase.Backpatching"/>）。</param>
        /// <exception cref="InvalidOperationException">非应用阶段调用时抛出。</exception>
        public void DeferBackpatch(string owner, Action<SaveContext> action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (Phase != SavePhase.Applying)
                throw new InvalidOperationException(
                    $"[Save] DeferBackpatch 仅在应用阶段（Applying）可用，当前为 {Phase}。");
            _backpatches.Add(new SaveBackpatch(owner, action));
        }

        /// <summary>收录一条加载告警。</summary>
        public void Warn(string message) => Warnings.Add(message);

        /// <summary>
        /// 记录一条「引用无法解析」：计数 + 告警。
        /// </summary>
        /// <param name="what">引用用途描述（如 "Trigger 目标"）。</param>
        /// <param name="guid">未能解析的 Guid。</param>
        public void WarnUnresolvedRef(string what, in Guid guid)
        {
            UnresolvedReferenceCount++;
            Warn($"[Save] {what} 引用的节点（Guid={guid}）不在当前场景中，已忽略该引用。");
        }
    }
}
