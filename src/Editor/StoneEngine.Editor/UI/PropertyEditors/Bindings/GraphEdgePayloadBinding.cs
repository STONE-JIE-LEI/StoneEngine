using System;
using StoneEngine.Editor.UI.Graph;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Graph 连线载荷（Edge.Payload 字符串）的字段适配，语义与 <see cref="GraphPayloadBinding{T}"/> 一致：
    /// 连续控件 PreviewThenPush + IGestureBracketBinding（Begin 快照整份 Payload，Apply 写 Payload 并标 live dirty，
    /// End 推一条 SetEdgePayloadCommand；取消回滚）；离散控件 ExecuteImmediate 一次变化一条 SetEdgePayloadCommand。
    /// 等价旧 TrackEdit / CommitEdgePayload 的撤销时机。
    /// </summary>
    public sealed class GraphEdgePayloadBinding<T> : PropertyBindingBase, IGestureBracketBinding
    {
        private readonly EditorApp _app;
        private readonly GraphEdge _edge;
        private readonly PropertyFieldDescriptor _descriptor;
        private readonly string _stateTargetKey;
        private readonly Func<T> _getValue;
        private readonly Action<T> _applyValue;
        private readonly Action _markLiveDirty;
        private readonly Action _markCommittedDirty;
        private readonly bool _continuous;
        private string? _beforePayload;

        public GraphEdgePayloadBinding(
            EditorApp app,
            GraphEdge edge,
            PropertyFieldDescriptor descriptor,
            string stateTargetKey,
            Func<T> getValue,
            Action<T> applyValue,
            Action markLiveDirty,
            Action markCommittedDirty,
            bool continuous)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _edge = edge ?? throw new ArgumentNullException(nameof(edge));
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _stateTargetKey = stateTargetKey ?? string.Empty;
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _applyValue = applyValue ?? throw new ArgumentNullException(nameof(applyValue));
            _markLiveDirty = markLiveDirty ?? (() => { });
            _markCommittedDirty = markCommittedDirty ?? (() => { });
            _continuous = continuous;
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy
            => _continuous ? FieldCommitPolicy.PreviewThenPush : FieldCommitPolicy.ExecuteImmediate;
        public override string StateTargetKey => _stateTargetKey;

        public override object? GetValue()
        {
            if (_continuous) _beforePayload ??= _edge.Payload;
            else _beforePayload = _edge.Payload;
            return _getValue();
        }

        public override object? SnapshotValue(object? value) => value;

        public override void ApplyPreview(object? value)
        {
            if (value is not T typed) return;
            _applyValue(typed);
            _markLiveDirty();
        }

        public override void ExecuteCommitted(object? before, object? after, string label)
        {
            if (after is not T typed) return;
            string oldPayload = _beforePayload ?? _edge.Payload;
            _beforePayload = null;
            _applyValue(typed);
            if (!string.Equals(_edge.Payload, oldPayload, StringComparison.Ordinal))
            {
                _app.Commands.Push(new SetEdgePayloadCommand(_edge, oldPayload, _edge.Payload));
                _markCommittedDirty();
            }
        }

        public override void PushAppliedCommit(object? before, object? after, string label) { }
        public override void NotifyDirty() { }

        public void BeginGesture()
        {
            _beforePayload = _edge.Payload;
        }

        public void EndGesture(bool commit)
        {
            string? before = _beforePayload;
            _beforePayload = null;
            if (before == null) return;
            if (!commit)
            {
                _edge.Payload = before;
                return;
            }
            if (string.Equals(_edge.Payload, before, StringComparison.Ordinal)) return;
            _app.Commands.Push(new SetEdgePayloadCommand(_edge, before, _edge.Payload));
            _markCommittedDirty();
        }
    }
}
