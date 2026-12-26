using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 字段提交策略状态机（不依赖 ImGui/模型，可用假 Binding 直接测）。
    /// 每个 sessionKey 维护手势基准；PreviewThenPush 的 BaselineBefore 只在手势首帧捕获，
    /// 松手帧即使控件返回 false，也由 GestureEnded 驱动补一条撤销。
    /// </summary>
    public sealed class PropertyEditCoordinator
    {
        private sealed class FieldSession
        {
            public object? BaselineBefore;
            public bool HasActiveSession;
            public bool IsBracket;
            public long Revision;
        }

        private readonly Dictionary<string, FieldSession> _sessions = new(StringComparer.Ordinal);

        /// <summary>当前活动的预览手势数（诊断/自检）。</summary>
        public int ActiveSessionCount
        {
            get
            {
                int count = 0;
                foreach (FieldSession session in _sessions.Values)
                    if (session.HasActiveSession) count++;
                return count;
            }
        }

        public bool HasActiveSession(string sessionKey)
            => _sessions.TryGetValue(sessionKey, out FieldSession? s) && s.HasActiveSession;

        /// <summary>外部 Undo/重载/切目标导致版本变化时丢弃旧基准；括号型 Binding 结束为取消。</summary>
        public void Prepare(string sessionKey, long revision = 0, IPropertyBinding? binding = null)
        {
            if (!_sessions.TryGetValue(sessionKey, out FieldSession? session)) return;
            if (session.Revision == revision) return;
            if (session.HasActiveSession && session.IsBracket && binding is IGestureBracketBinding bracket)
                bracket.EndGesture(false);
            _sessions.Remove(sessionKey);
        }

        /// <summary>直接丢弃一个字段的会话（不触发 Push；目标切换时由 Host 调用）。</summary>
        public void Discard(string sessionKey, bool cancelBracket = false, IPropertyBinding? binding = null)
        {
            if (!_sessions.TryGetValue(sessionKey, out FieldSession? session)) return;
            if (cancelBracket && session.HasActiveSession && session.IsBracket && binding is IGestureBracketBinding bracket)
                bracket.EndGesture(false);
            _sessions.Remove(sessionKey);
        }

        public void Reset() => _sessions.Clear();

        /// <summary>
        /// 执行一个字段本帧的结果。beforeFrame 必须在任何 ApplyPreview 之前读取。
        /// 返回值用于调用方记录（通常原样返回 result）。
        /// </summary>
        public PropertyFieldResult Apply(
            string sessionKey,
            IPropertyBinding binding,
            object? beforeFrame,
            in PropertyFieldResult result,
            string? label = null)
        {
            if (string.IsNullOrEmpty(sessionKey)) throw new ArgumentException("sessionKey required", nameof(sessionKey));
            if (binding == null) throw new ArgumentNullException(nameof(binding));
            string effectiveLabel = string.IsNullOrEmpty(label) ? binding.Descriptor.Label : label;

            switch (binding.CommitPolicy)
            {
                case FieldCommitPolicy.ExecuteImmediate:
                {
                    // 若曾有未结束会话（策略切换等），直接丢弃，避免旧基准误压栈。
                    if (_sessions.TryGetValue(sessionKey, out FieldSession? stale) && stale.HasActiveSession)
                    {
                        if (stale.IsBracket && binding is IGestureBracketBinding staleBracket)
                            staleBracket.EndGesture(false);
                        _sessions.Remove(sessionKey);
                    }
                    if (result.ValueChanged && !binding.ValuesEqual(beforeFrame, result.Value))
                        binding.ExecuteCommitted(beforeFrame, result.Value, effectiveLabel);
                    return result;
                }

                case FieldCommitPolicy.DraftOnly:
                {
                    if (result.ValueChanged)
                    {
                        binding.ApplyPreview(result.Value);
                        binding.NotifyDirty();
                    }
                    return result;
                }

                case FieldCommitPolicy.PreviewThenPush:
                    return ApplyPreviewThenPush(sessionKey, binding, beforeFrame, result, effectiveLabel);

                default:
                    throw new ArgumentOutOfRangeException(nameof(binding), binding.CommitPolicy, "unknown commit policy");
            }
        }

        private PropertyFieldResult ApplyPreviewThenPush(
            string sessionKey,
            IPropertyBinding binding,
            object? beforeFrame,
            in PropertyFieldResult result,
            string label)
        {
            if (!_sessions.TryGetValue(sessionKey, out FieldSession? session))
            {
                session = new FieldSession { Revision = binding.GetRevision() };
                _sessions[sessionKey] = session;
            }

            // Cancel：括号型回滚模型；普通 Binding 用基准值恢复预览值；不压撤销。
            if (result.Phase == FieldEditPhase.Cancel)
            {
                if (session.HasActiveSession)
                {
                    if (session.IsBracket && binding is IGestureBracketBinding cancelBracket)
                        cancelBracket.EndGesture(false);
                    else
                        binding.ApplyPreview(session.BaselineBefore);
                    session.HasActiveSession = false;
                    _sessions.Remove(sessionKey);
                }
                return result;
            }

            bool start = !session.HasActiveSession && (result.ValueChanged || result.Phase == FieldEditPhase.Preview);
            if (start)
            {
                session.BaselineBefore = session.IsBracket ? null : binding.SnapshotValue(beforeFrame);
                session.HasActiveSession = true;
                if (binding is IGestureBracketBinding startBracket)
                {
                    session.IsBracket = true;
                    startBracket.BeginGesture();
                }
            }

            bool isEnd = result.GestureEnded || result.Phase == FieldEditPhase.Commit;

            if (result.ValueChanged)
                binding.ApplyPreview(result.Value);

            if (isEnd && session.HasActiveSession)
            {
                if (session.IsBracket && binding is IGestureBracketBinding endBracket)
                {
                    endBracket.EndGesture(true);
                }
                else
                {
                    object? after = result.ValueChanged ? result.Value : binding.GetValue();
                    if (!binding.ValuesEqual(session.BaselineBefore, after))
                    {
                        binding.PushAppliedCommit(
                            session.BaselineBefore,
                            binding.SnapshotValue(after),
                            label);
                    }
                }
                session.HasActiveSession = false;
                _sessions.Remove(sessionKey);
            }
            return result;
        }
    }
}
