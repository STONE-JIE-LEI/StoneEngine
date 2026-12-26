using System;
using StoneEngine.Editor.CanvasEdit;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Canvas 图元字段适配：Preview 直接改 CanvasCommand 并 MarkDirty，手势括号交给
    /// CanvasEditSession.BeginGesture/EndGesture（整份资产快照，一次手势一条撤销）。
    /// Coordinator 识别 IGestureBracketBinding 后不再自行 Push，避免双份撤销。
    /// </summary>
    public sealed class CanvasPropertyBinding<T> : PropertyBindingBase, IGestureBracketBinding
    {
        private readonly CanvasEditSession _session;
        private readonly Func<T> _getValue;
        private readonly Action<T> _applyValue;
        private readonly PropertyFieldDescriptor _descriptor;

        public CanvasPropertyBinding(
            CanvasEditSession session,
            PropertyFieldDescriptor descriptor,
            Func<T> getValue,
            Action<T> applyValue)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _applyValue = applyValue ?? throw new ArgumentNullException(nameof(applyValue));
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy => FieldCommitPolicy.PreviewThenPush;
        public override string StateTargetKey
            => $"Canvas/{_session.NodeGuid:N}/{_session.SelectedShapeId ?? string.Empty}";

        public override object? GetValue() => _getValue();

        public override object? SnapshotValue(object? value) => value; // T 均为值类型（float/Vector2/RectangleF）

        public override void ApplyPreview(object? value)
        {
            if (value is not T typed) return;
            _applyValue(typed);
            _session.MarkDirty();
        }

        public override void ExecuteCommitted(object? before, object? after, string label)
        {
            // 正常路径由预览 + EndGesture 完成；直接调用时保持同样的「改值 + 脏标记」语义。
            ApplyPreview(after);
        }

        public override void PushAppliedCommit(object? before, object? after, string label)
        {
            // IGestureBracketBinding 负责快照，Coordinator 不应再补普通命令。
        }

        public void BeginGesture() => _session.BeginGesture();

        public void EndGesture(bool commit) => _session.EndGesture(commit);
    }
}
