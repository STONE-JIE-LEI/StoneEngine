using System;
using StoneEngine.Editor.UI.Graph;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Graph 域载荷（参数表 / 变量表 DomainPayload 字符串）的字段适配。
    /// 连续控件（Int/Float/Text/Vector 分量）：PreviewThenPush + IGestureBracketBinding；Begin 快照 DomainPayload，
    /// Apply 写模型 + 调用的 apply 回写 DomainPayload 并标 live dirty，End 推一条 SetDomainPayloadCommand（带命令名），
    /// 取消回滚基线；离散控件（Bool Choice）：ExecuteImmediate，一次变化一条命令。
    /// 等价旧 ApplyGenericVariables/ApplyParameters + TrackDomainEdit/PushDomainEdit 的撤销时机。
    /// </summary>
    public sealed class GraphDomainBinding<T> : PropertyBindingBase, IGestureBracketBinding
    {
        private readonly EditorApp _app;
        private readonly GraphDocument _document;
        private readonly PropertyFieldDescriptor _descriptor;
        private readonly string _stateTargetKey;
        private readonly Func<T> _getValue;
        private readonly Action<T> _applyValue;
        private readonly string _commandName;
        private readonly Action _markLiveDirty;
        private readonly Action _markCommittedDirty;
        private readonly bool _continuous;
        private string? _beforePayload;

        public GraphDomainBinding(
            EditorApp app,
            GraphDocument document,
            PropertyFieldDescriptor descriptor,
            string stateTargetKey,
            Func<T> getValue,
            Action<T> applyValue,
            string commandName,
            Action markLiveDirty,
            Action markCommittedDirty,
            bool continuous)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _document = document ?? throw new ArgumentNullException(nameof(document));
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _stateTargetKey = stateTargetKey ?? string.Empty;
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _applyValue = applyValue ?? throw new ArgumentNullException(nameof(applyValue));
            _commandName = string.IsNullOrEmpty(commandName) ? descriptor.Label : commandName;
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
            if (_continuous) _beforePayload ??= _document.DomainPayload;
            else _beforePayload = _document.DomainPayload;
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
            string oldPayload = _beforePayload ?? _document.DomainPayload;
            _beforePayload = null;
            _applyValue(typed);
            if (string.Equals(_document.DomainPayload, oldPayload, StringComparison.Ordinal)) return;
            _app.Commands.Push(new SetDomainPayloadCommand(
                _document, oldPayload, _document.DomainPayload, _commandName));
            _markCommittedDirty();
        }

        public override void PushAppliedCommit(object? before, object? after, string label) { }
        public override void NotifyDirty() { }

        public void BeginGesture()
        {
            _beforePayload = _document.DomainPayload;
        }

        public void EndGesture(bool commit)
        {
            string? before = _beforePayload;
            _beforePayload = null;
            if (before == null) return;
            if (!commit)
            {
                _document.DomainPayload = before;
                return;
            }
            if (string.Equals(_document.DomainPayload, before, StringComparison.Ordinal)) return;
            _app.Commands.Push(new SetDomainPayloadCommand(
                _document, before, _document.DomainPayload, _commandName));
            _markCommittedDirty();
        }
    }
}
