using System;
using StoneEngine.Editor.CanvasEdit;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Canvas 离散控件适配（Checkbox 等）：一次切换 = 立刻 CommitProperty 一份资产快照，
    /// 不做预览/手势括号；命令名保留旧文案（如「切换填充」「水平翻转」）。
    /// </summary>
    public sealed class CanvasCommitBinding<T> : PropertyBindingBase
    {
        private readonly CanvasEditSession _session;
        private readonly PropertyFieldDescriptor _descriptor;
        private readonly Func<T> _getValue;
        private readonly Action<T> _applyValue;
        private readonly string _commandName;

        public CanvasCommitBinding(
            CanvasEditSession session,
            PropertyFieldDescriptor descriptor,
            Func<T> getValue,
            Action<T> applyValue,
            string commandName)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _applyValue = applyValue ?? throw new ArgumentNullException(nameof(applyValue));
            _commandName = string.IsNullOrEmpty(commandName) ? descriptor.Label : commandName;
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy => FieldCommitPolicy.ExecuteImmediate;
        public override string StateTargetKey
            => $"Canvas/{_session.NodeGuid:N}/{_session.SelectedShapeId ?? string.Empty}/commit";

        public override object? GetValue() => _getValue();
        public override object? SnapshotValue(object? value) => value;

        public override void ApplyPreview(object? value)
        {
            if (value is not T typed) return;
            _applyValue(typed);
            _session.MarkDirty();
        }

        public override void ExecuteCommitted(object? before, object? after, string label)
        {
            if (after is not T typed) return;
            _session.CommitProperty(_commandName, _ => _applyValue(typed));
        }

        public override void PushAppliedCommit(object? before, object? after, string label) { }
        public override void NotifyDirty() { }
    }
}
