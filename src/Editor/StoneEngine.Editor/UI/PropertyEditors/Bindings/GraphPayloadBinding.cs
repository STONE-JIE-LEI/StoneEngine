using System;
using StoneEngine.Editor.UI.Graph;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Graph 节点参数载荷（Payload 字符串）的字段适配：
    /// - 连续控件（Int/Float/Text）：PreviewThenPush + IGestureBracketBinding；BeginGesture 快照整个 Payload，
    ///   ApplyPreview 写 Payload 并标 live dirty，EndGesture 在纯文本变化时推一条 SetNodePayloadCommand
    ///   （等价旧 TrackEdit 的激活快照 + 失焦入栈）。
    /// - 离散控件（Bool/Enum）：ExecuteImmediate，一次变化一条 SetNodePayloadCommand（等价旧 CommitPayload）。
    /// 字段 Drawer 仍只产出值，不接触 Payload/命令栈。
    /// </summary>
    public sealed class GraphPayloadBinding<T> : PropertyBindingBase, IGestureBracketBinding
    {
        private readonly EditorApp _app;
        private readonly GraphNode _node;
        private readonly PropertyFieldDescriptor _descriptor;
        private readonly string _stateTargetKey;
        private readonly Func<T> _getValue;
        private readonly Action<T> _applyValue;
        private readonly Action _markLiveDirty;
        private readonly Action _markCommittedDirty;
        private readonly bool _continuous;
        private string? _beforePayload;

        public GraphPayloadBinding(
            EditorApp app,
            GraphNode node,
            PropertyFieldDescriptor descriptor,
            string stateTargetKey,
            Func<T> getValue,
            Action<T> applyValue,
            Action markLiveDirty,
            Action markCommittedDirty,
            bool continuous)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _node = node ?? throw new ArgumentNullException(nameof(node));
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
            if (_continuous) _beforePayload ??= _node.Payload;
            else _beforePayload = _node.Payload;
            return _getValue();
        }

        // Payload 是字符串快照，T 是标量/字符串值；基线由 BeginGesture/_beforePayload 持有。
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
            string oldPayload = _beforePayload ?? _node.Payload;
            _beforePayload = null;
            _applyValue(typed);
            if (!string.Equals(_node.Payload, oldPayload, StringComparison.Ordinal))
            {
                _app.Commands.Push(new SetNodePayloadCommand(_node, oldPayload, _node.Payload));
                _markCommittedDirty();
            }
        }

        public override void PushAppliedCommit(object? before, object? after, string label) { }
        public override void NotifyDirty() { }

        public void BeginGesture()
        {
            _beforePayload = _node.Payload;
        }

        public void EndGesture(bool commit)
        {
            string? before = _beforePayload;
            _beforePayload = null;
            if (before == null) return;
            if (!commit)
            {
                _node.Payload = before;
                return;
            }
            if (string.Equals(_node.Payload, before, StringComparison.Ordinal)) return;
            _app.Commands.Push(new SetNodePayloadCommand(_node, before, _node.Payload));
            _markCommittedDirty();
        }
    }
}
