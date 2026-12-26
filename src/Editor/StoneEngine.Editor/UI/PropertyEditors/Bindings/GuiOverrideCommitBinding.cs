using System;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// GUI 覆盖草稿的离散值绑定（Bool/Enum）：ExecuteImmediate。
    /// ExecuteCommitted 调用调用方 lambda；该 lambda 负责 set(draft) + PushDraft（EditOverrides 一次一条命令）。
    /// 不预写实时草稿，保持旧 BoolRow / 覆盖 Enum 的「点击即一条覆盖命令」语义。
    /// </summary>
    public sealed class GuiOverrideCommitBinding<T> : PropertyBindingBase
    {
        private readonly PropertyFieldDescriptor _descriptor;
        private readonly string _stateTargetKey;
        private readonly Func<T> _getValue;
        private readonly Action<T> _commit;

        public GuiOverrideCommitBinding(
            PropertyFieldDescriptor descriptor,
            string stateTargetKey,
            Func<T> getValue,
            Action<T> commit)
        {
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _stateTargetKey = stateTargetKey ?? string.Empty;
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _commit = commit ?? throw new ArgumentNullException(nameof(commit));
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy => FieldCommitPolicy.ExecuteImmediate;
        public override string StateTargetKey => _stateTargetKey;

        public override object? GetValue() => _getValue();
        public override object? SnapshotValue(object? value) => value;
        public override void ApplyPreview(object? value) { }

        public override void ExecuteCommitted(object? before, object? after, string label)
        {
            if (after is T typed) _commit(typed);
        }

        public override void PushAppliedCommit(object? before, object? after, string label) { }
        public override void NotifyDirty() { }
    }
}
