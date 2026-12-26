using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>一次字段绘制的聚合结果。Value 仅在 ValueChanged 时有意义；结束帧可只带 GestureEnded。</summary>
    public readonly record struct PropertyFieldResult(
        object? Value,
        bool ValueChanged,
        FieldEditPhase Phase,
        bool GestureEnded)
    {
        public static readonly PropertyFieldResult Unchanged =
            new(null, false, FieldEditPhase.None, false);

        public static PropertyFieldResult Preview(object? value)
            => new(value, true, FieldEditPhase.Preview, false);

        public static PropertyFieldResult Commit(object? value)
            => new(value, true, FieldEditPhase.Commit, false);

        public static PropertyFieldResult EndGesture()
            => new(null, false, FieldEditPhase.None, true);
    }

    /// <summary>控件内部跨帧状态槽；由 Host 按（面板, 目标, 字段）隔离持有，不跨目标串草稿。</summary>
    public interface IFieldTransientState
    {
        bool TryGet<T>(string slot, out T value);
        void Set<T>(string slot, T value);
        void Clear();
    }

    /// <summary>极简的实现；仅由 Host/Coordinator 的字段槽持有。</summary>
    public sealed class FieldTransientState : IFieldTransientState
    {
        private readonly Dictionary<string, object?> _slots = new(StringComparer.Ordinal);

        public bool TryGet<T>(string slot, out T value)
        {
            if (_slots.TryGetValue(slot, out object? stored) && stored is T typed)
            {
                value = typed;
                return true;
            }
            value = default!;
            return false;
        }

        public void Set<T>(string slot, T value) => _slots[slot] = value;

        public void Clear() => _slots.Clear();

        /// <summary>热路径/测试观察用；不是公共契约。</summary>
        internal int SlotCount => _slots.Count;
    }

    /// <summary>单字段绘制上下文（普通 struct，便于 lambda 捕获）。</summary>
    public readonly struct PropertyFieldContext
    {
        public required string Id { get; init; }
        public required PropertyFieldDescriptor Descriptor { get; init; }
        public object? Value { get; init; }
        public PropertyFieldOptions Options { get; init; }
        public IPropertyEditorServices Services { get; init; }
        public IFieldTransientState State { get; init; }

        /// <summary>当前字段的 Binding；容器/复合 Drawer 可用它读取 Depth 或结构化子绑定。</summary>
        public IPropertyBinding? Binding { get; init; }

        /// <summary>当前 Host；容器 Drawer 借此把子字段递归回统一的行外壳/协调器，而不是另写一套控件。</summary>
        public PropertyFieldHost? Host { get; init; }
    }

    /// <summary>纯控件抽屉：只画控件、算值与聚合手势，不写模型、不压撤销栈。</summary>
    public interface IPropertyFieldDrawer
    {
        string Key { get; }
        bool CanDraw(PropertyFieldDescriptor descriptor);
        PropertyFieldResult Draw(in PropertyFieldContext context);
    }
}
