using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 脚本越界记录（底层成员被脚本主动触发的观测数据）。
    /// </summary>
    public sealed class ScriptViolation
    {
        /// <summary>被触发的底层成员（<c>Type.Member</c> 或 <c>Type</c>）。</summary>
        public string Member { get; set; } = string.Empty;

        /// <summary>底层类别（取自 <see cref="EngineBottomAttribute.Category"/>）。</summary>
        public EngineBottomCategory Category { get; set; }

        /// <summary>触发时的脚本类型全名（未知时为空）。</summary>
        public string? ScriptType { get; set; }

        /// <summary>原因说明（取自特性的 <c>Reason</c>，或守卫侧的补充说明）。</summary>
        public string Reason { get; set; } = string.Empty;

        /// <summary>发生时刻（本地时间）。</summary>
        public DateTime Timestamp { get; set; }

        /// <inheritdoc />
        public override string ToString() =>
            $"[{Timestamp:HH:mm:ss}] {Member}（{Category}）{(ScriptType != null ? " @ " + ScriptType : string.Empty)} {Reason}";
    }
}