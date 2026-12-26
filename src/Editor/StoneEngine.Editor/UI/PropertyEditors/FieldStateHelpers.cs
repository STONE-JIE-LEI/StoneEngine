using System;
using System.Globalization;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>各 Drawer 共用的小型跨帧状态计算；不保存静态状态，调用方传入自己的槽位键。</summary>
    internal static class FieldGestureState
    {
        /// <summary>
        /// 记录本帧是否仍有任一子控件激活；返回「上帧激活且本帧全部失活」= 手势结束。
        /// ImGui 的 Drag/Input 松手帧通常返回 false，因此结束必须独立判断，不能只看 Phase。
        /// </summary>
        public static bool Update(IFieldTransientState state, string slot, bool anyItemActiveNow)
        {
            bool wasActive = state.TryGet<bool>(slot, out bool previous) && previous;
            state.Set(slot, anyItemActiveNow);
            return wasActive && !anyItemActiveNow;
        }

        /// <summary>上帧是否激活（供文本缓冲区判断是否需要接受外部刷新）。</summary>
        public static bool WasActive(IFieldTransientState state, string slot)
            => state.TryGet<bool>(slot, out bool previous) && previous;
    }

    /// <summary>
    /// 跨帧文本/数字草稿槽。关键约束：失焦且外部值变了就丢弃旧草稿；处于编辑中则保留用户中间态，
    /// 避免 long 输入 "-"、多位数时每帧被模型值回填覆盖。
    /// </summary>
    internal sealed class FieldTextBuffer
    {
        private readonly string _slot;
        private readonly IFieldTransientState _state;

        public FieldTextBuffer(IFieldTransientState state, string slot)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _slot = slot;
        }

        public string Get(string currentText)
        {
            bool wasActive = FieldGestureState.WasActive(_state, _slot + ".active");
            bool has = _state.TryGet<string>(_slot, out string? buffer);
            if (!has || buffer == null || (!wasActive && !string.Equals(buffer, currentText, StringComparison.Ordinal)))
            {
                buffer = currentText;
                _state.Set(_slot, buffer);
            }
            return buffer;
        }

        public void Set(string buffer) => _state.Set(_slot, buffer ?? string.Empty);

        /// <summary>失焦后草稿仍无效时回到模型值，避免下一帧重新进入编辑显示旧输入。</summary>
        public void Reset(string currentText, string slot = ".active")
        {
            _state.Set(_slot, currentText ?? string.Empty);
            _state.Set(_slot + slot, false);
        }
    }
}
