using System;
using System.Collections.Generic;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// GUI 覆盖草稿的连续值绑定（Int/Float/Text/Color）：
    /// 预览时只改 draft 并实时写入 node.Overrides（调用方 lambda 负责 set + WriteDraftLive + Notify）；
    /// 手势开始克隆整份覆盖表作为 before，结束时一次 <see cref="GuiEditSession.CommitOverrides"/> 入栈一个
    /// GuiOverrideCommand（命令名「覆盖 X」）；等同旧 TrackDraftEdit 的激活快照 + 失焦补命令。
    /// </summary>
    public sealed class GuiOverrideBinding<T> : PropertyBindingBase, IGestureBracketBinding
    {
        private readonly GuiEditSession _session;
        private readonly GuiNodeData _node;
        private readonly PropertyFieldDescriptor _descriptor;
        private readonly string _stateTargetKey;
        private readonly Func<T> _getValue;
        private readonly Action<T> _applyPreview;
        private readonly string _commandName;
        private List<GuiNodeOverride>? _beforeSnapshot;

        public GuiOverrideBinding(
            GuiEditSession session,
            GuiNodeData node,
            PropertyFieldDescriptor descriptor,
            string stateTargetKey,
            Func<T> getValue,
            Action<T> applyPreview,
            string commandName)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _node = node ?? throw new ArgumentNullException(nameof(node));
            _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            _stateTargetKey = stateTargetKey ?? string.Empty;
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _applyPreview = applyPreview ?? throw new ArgumentNullException(nameof(applyPreview));
            _commandName = string.IsNullOrEmpty(commandName) ? descriptor.Label : commandName;
        }

        public override PropertyFieldDescriptor Descriptor => _descriptor;
        public override FieldCommitPolicy CommitPolicy => FieldCommitPolicy.PreviewThenPush;
        public override string StateTargetKey => _stateTargetKey;

        public override object? GetValue() => _getValue();
        public override object? SnapshotValue(object? value) => value;

        public override void ApplyPreview(object? value)
        {
            if (value is T typed) _applyPreview(typed);
        }

        public override void ExecuteCommitted(object? before, object? after, string label)
        {
            // PreviewThenPush 不走这里；仅防御性保持与 ApplyPreview 相同语义。
            ApplyPreview(after);
        }

        public override void PushAppliedCommit(object? before, object? after, string label)
        {
            // 手势括号（IGestureBracketBinding）负责整表快照，Coordinator 不再补普通命令。
        }

        public override void NotifyDirty() { }

        public void BeginGesture()
        {
            _beforeSnapshot = GuiOverrideCommand.Clone(_node.Overrides);
        }

        public void EndGesture(bool commit)
        {
            List<GuiNodeOverride>? before = _beforeSnapshot;
            _beforeSnapshot = null;
            if (before == null) return;
            if (commit)
            {
                _session.CommitOverrides(_node, before, _commandName);
            }
            else
            {
                // 取消预览：回滚实时写进节点的覆盖表，避免无命令残留。
                _node.Overrides = GuiOverrideCommand.Clone(before);
            }
        }
    }
}
