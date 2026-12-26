using System;
using StoneEngine.Editor.Gui;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// GUI 控件树节点属性的值命令适配：
    /// - 连续控件（文本/整数/浮点）用 PreviewThenPush：每帧 set + NotifyProperties，失焦时补一条
    ///   GuiValueCommand&lt;T&gt;（等价旧 TrackEdit 的“激活帧快照 + 失焦入栈”）。
    /// - 离散控件（bool）用 ExecuteImmediate：点击即 Commands.Execute 一条命令（等价旧 BoolField）。
    /// 不写 GuiNodeData.Properties 的覆盖表；覆盖编辑仍走专用 GuiEditorPanel.Overrides。
    /// </summary>
    public sealed class GuiNodePropertyBinding<T> : PropertyBindingBase
    {
        private readonly GuiEditSession _session;
        private readonly Func<T> _getValue;
        private readonly Action<T> _applyValue;
        private readonly string _commandName;
        private readonly GuiChangeKind _changeKind;
        private readonly string? _previewStatus;
        private readonly string? _commitStatus;
        private readonly PropertyFieldDescriptor _descriptor;
        private readonly string _stateTargetKey;

        public GuiNodePropertyBinding(
            GuiEditSession session,
            PropertyFieldDescriptor descriptor,
            string stateTargetKey,
            Func<T> getValue,
            Action<T> applyValue,
            string commandName,
            FieldCommitPolicy commitPolicy = FieldCommitPolicy.PreviewThenPush,
            GuiChangeKind changeKind = GuiChangeKind.Properties,
            string? previewStatus = null,
            string? commitStatus = null)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _stateTargetKey = stateTargetKey ?? string.Empty;
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _applyValue = applyValue ?? throw new ArgumentNullException(nameof(applyValue));
            _commandName = string.IsNullOrEmpty(commandName) ? descriptor.Label : commandName;
            CommitPolicy = commitPolicy;
            _changeKind = changeKind;
            _previewStatus = previewStatus;
            _commitStatus = commitStatus;
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override string StateTargetKey => _stateTargetKey;
        public override object? GetValue() => _getValue();

        public override object? SnapshotValue(object? value)
        {
            // T 为 string/int/float/bool 等不可变标量（或安全值类型）；按值返回即可。
            return value;
        }

        public override void ApplyPreview(object? value)
        {
            if (value is not T typed) return;
            _applyValue(typed);
            _session.NotifyProperties(_previewStatus);
        }

        public override void ExecuteCommitted(object? before, object? after, string label)
        {
            if (before is not T oldValue || after is not T newValue) return;
            _session.Commands.Execute(new GuiValueCommand<T>(_commandName, oldValue, newValue, _applyValue, _changeKind));
            _session.NotifyProperties(_commitStatus);
        }

        public override void PushAppliedCommit(object? before, object? after, string label)
        {
            if (before is not T oldValue || after is not T newValue) return;
            _session.Commands.Push(new GuiValueCommand<T>(_commandName, oldValue, newValue, _applyValue, _changeKind));
            _session.NotifyProperties();
        }

        public override void NotifyDirty() { }
    }
}
