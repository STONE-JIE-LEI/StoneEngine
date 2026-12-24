using System;
using System.Collections.Generic;
using StoneEngine.Editor.Commands;
using StoneEngine.GUI;

namespace StoneEngine.Editor.Gui
{
    /// <summary>GUI 控件树编辑的变更类别（决定活预览是“就地改属性”还是“重建控件树”）。</summary>
    public enum GuiChangeKind
    {
        /// <summary>只改了选中集（不脏、不重建）。</summary>
        Selection,
        /// <summary>属性/布局变化（就地同步运行时控件）。</summary>
        Properties,
        /// <summary>增删/重排/粘贴（需要重建运行时控件树）。</summary>
        Structure,
        /// <summary>整份资产换掉（重新加载/初次绑定）。</summary>
        Reload,
    }

    /// <summary>带变更类别的 GUI 撤销命令（<see cref="GuiEditSession.Undo"/> 据此刷新活预览）。</summary>
    public interface IGuiCommand : IEditorCommand
    {
        /// <summary>该命令造成的变更类别。</summary>
        GuiChangeKind Change { get; }
    }

    /// <summary>节点布局快照（本地坐标：相对父容器，单位设计像素）。</summary>
    public readonly struct GuiLayoutState
    {
        /// <summary>控件。</summary>
        public GuiNodeData Node { get; }

        /// <summary>X。</summary>
        public int X { get; }

        /// <summary>Y。</summary>
        public int Y { get; }

        /// <summary>宽。</summary>
        public int Width { get; }

        /// <summary>高。</summary>
        public int Height { get; }

        /// <summary>记录控件当前布局。</summary>
        public GuiLayoutState(GuiNodeData node)
        {
            Node = node;
            X = node.X;
            Y = node.Y;
            Width = node.Width;
            Height = node.Height;
        }

        /// <summary>写回布局。</summary>
        public void Apply()
        {
            Node.X = X;
            Node.Y = Y;
            Node.Width = Width;
            Node.Height = Height;
        }
    }

    /// <summary>
    /// 移动/缩放命令：一次拖拽 = 一条命令（多选时一条命令含多个节点）。
    /// <para>拖拽过程中由控制器直接改节点并刷活预览，松开鼠标时用 <see cref="CommandStack.Push"/> 入栈。</para>
    /// </summary>
    public sealed class GuiLayoutCommand : IGuiCommand
    {
        private readonly (GuiLayoutState Before, GuiLayoutState After)[] _items;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change => GuiChangeKind.Properties;

        /// <summary>创建布局命令。</summary>
        public GuiLayoutCommand(string name, IReadOnlyList<(GuiLayoutState Before, GuiLayoutState After)> items)
        {
            Name = name;
            _items = new (GuiLayoutState, GuiLayoutState)[items.Count];
            for (int i = 0; i < items.Count; i++) _items[i] = items[i];
        }

        /// <inheritdoc/>
        public void Do()
        {
            foreach (var item in _items) item.After.Apply();
        }

        /// <inheritdoc/>
        public void Undo()
        {
            foreach (var item in _items) item.Before.Apply();
        }
    }

    /// <summary>
    /// 组合控件根面板设计尺寸命令（视口拖拽根面板边/角时用）：
    /// 同时写 <see cref="GuiTreeAsset.DesignWidth/DesignHeight"/> 与根节点宽高，撤销一致。
    /// </summary>
    public sealed class GuiCompositeDesignSizeCommand : IGuiCommand
    {
        private readonly GuiTreeAsset _asset;
        private readonly int _beforeW, _beforeH, _afterW, _afterH;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change => GuiChangeKind.Properties;

        /// <summary>创建命令。</summary>
        public GuiCompositeDesignSizeCommand(GuiTreeAsset asset, int beforeW, int beforeH,
            int afterW, int afterH, string name = "调整组合控件尺寸")
        {
            _asset = asset ?? throw new ArgumentNullException(nameof(asset));
            _beforeW = Math.Clamp(beforeW, 1, 16384);
            _beforeH = Math.Clamp(beforeH, 1, 16384);
            _afterW = Math.Clamp(afterW, 1, 16384);
            _afterH = Math.Clamp(afterH, 1, 16384);
            Name = name;
        }

        /// <inheritdoc/>
        public void Do() => Apply(_afterW, _afterH);

        /// <inheritdoc/>
        public void Undo() => Apply(_beforeW, _beforeH);

        private void Apply(int width, int height)
        {
            _asset.DesignWidth = width;
            _asset.DesignHeight = height;
            if (_asset.Root == null) return;
            _asset.Root.X = 0;
            _asset.Root.Y = 0;
            _asset.Root.Width = width;
            _asset.Root.Height = height;
        }
    }

    /// <summary>单个任意类型值的命令（面板属性编辑用：名称/文本/可见/数值…）。</summary>
    public sealed class GuiValueCommand<T> : IGuiCommand
    {
        private readonly Action<T> _apply;
        private readonly T _before;
        private readonly T _after;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change { get; }

        /// <summary>创建值命令。</summary>
        /// <param name="name">命令名（撤销菜单显示）。</param>
        /// <param name="before">旧值。</param>
        /// <param name="after">新值。</param>
        /// <param name="apply">写回动作。</param>
        /// <param name="change">变更类别（资产级外观/字体用 <see cref="GuiChangeKind.Reload"/> 触发活预览重建）。</param>
        public GuiValueCommand(string name, T before, T after, Action<T> apply,
            GuiChangeKind change = GuiChangeKind.Properties)
        {
            Name = name;
            _before = before;
            _after = after;
            _apply = apply;
            Change = change;
        }

        /// <inheritdoc/>
        public void Do() => _apply(_after);

        /// <inheritdoc/>
        public void Undo() => _apply(_before);
    }

    /// <summary>
    /// 组合实例覆盖编辑命令：整表快照替换（增/删/改字段都走这一条）。
    /// <para>★ 覆盖只影响「克隆 → 打补丁 → 烘焙」，活预览必须重建，所以
    /// <see cref="Change"/> 恒为 <see cref="GuiChangeKind.Structure"/>。</para>
    /// <para>★ Do/Undo 都塞**深拷贝**：调用方持有的是编辑缓冲，不能与撤销栈共享对象。</para>
    /// </summary>
    /// <summary>
    /// 数据绑定表编辑（一条命令 = 一次绑定增删改）。
    /// <para>★ before/after 各存一份**深拷贝**（照 <see cref="GuiOverrideCommand"/> 的教训：
    /// 共享列表会让撤销与活树互相污染）。</para>
    /// <para>★ <see cref="Change"/> 用 Properties：绑定不改变控件树结构，撤销后走就地 Apply 即可。</para>
    /// </summary>
    public sealed class GuiBindingCommand : IGuiCommand
    {
        private readonly GuiNodeData _node;
        private readonly List<GuiBinding>? _before;
        private readonly List<GuiBinding>? _after;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change => GuiChangeKind.Properties;

        /// <summary>创建绑定命令。</summary>
        public GuiBindingCommand(string name, GuiNodeData node,
            List<GuiBinding>? before, List<GuiBinding>? after)
        {
            Name = name;
            _node = node ?? throw new ArgumentNullException(nameof(node));
            _before = Clone(before);
            _after = Clone(after);
        }

        /// <inheritdoc/>
        public void Do() => _node.Bindings = Clone(_after);

        /// <inheritdoc/>
        public void Undo() => _node.Bindings = Clone(_before);

        /// <summary>绑定表深拷贝（空表归 null，避免资产里出现空数组）。</summary>
        public static List<GuiBinding>? Clone(List<GuiBinding>? source)
        {
            if (source == null || source.Count == 0) return null;
            var copy = new List<GuiBinding>(source.Count);
            foreach (GuiBinding binding in source)
            {
                if (binding != null) copy.Add(binding.Clone());
            }
            return copy.Count == 0 ? null : copy;
        }
    }

    /// <summary>「双向数据源绑定」独立撤销命令（只读写 <see cref="GuiNodeData.TwoWayBindings"/>，与旧 GuiBindingCommand 隔离）。</summary>
    public sealed class GuiTwoWayBindingCommand : IGuiCommand
    {
        private readonly GuiNodeData _node;
        private readonly List<TwoWayDataBinding>? _before;
        private readonly List<TwoWayDataBinding>? _after;

        public string Name { get; }
        public GuiChangeKind Change => GuiChangeKind.Properties;

        public GuiTwoWayBindingCommand(string name, GuiNodeData node,
            List<TwoWayDataBinding>? before, List<TwoWayDataBinding>? after)
        {
            Name = name;
            _node = node ?? throw new ArgumentNullException(nameof(node));
            _before = Clone(before);
            _after = Clone(after);
        }

        public void Do() => _node.TwoWayBindings = Clone(_after);
        public void Undo() => _node.TwoWayBindings = Clone(_before);

        public static List<TwoWayDataBinding>? Clone(List<TwoWayDataBinding>? source)
        {
            if (source == null || source.Count == 0) return null;
            var copy = new List<TwoWayDataBinding>(source.Count);
            foreach (TwoWayDataBinding tw in source)
            {
                if (tw != null) copy.Add(tw.Clone());
            }
            return copy.Count == 0 ? null : copy;
        }
    }

    public sealed class GuiOverrideCommand : IGuiCommand
    {
        private readonly GuiNodeData _node;
        private readonly List<GuiNodeOverride>? _before;
        private readonly List<GuiNodeOverride>? _after;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change => GuiChangeKind.Structure;

        /// <summary>创建覆盖命令（before/after 由调用方各给一份快照）。</summary>
        public GuiOverrideCommand(string name, GuiNodeData node,
            List<GuiNodeOverride>? before, List<GuiNodeOverride>? after)
        {
            Name = name;
            _node = node ?? throw new ArgumentNullException(nameof(node));
            _before = Clone(before);
            _after = Clone(after);
        }

        /// <inheritdoc/>
        public void Do() => _node.Overrides = Clone(_after);

        /// <inheritdoc/>
        public void Undo() => _node.Overrides = Clone(_before);

        /// <summary>覆盖表深拷贝（空表归 null，避免资产里出现空数组）。</summary>
        public static List<GuiNodeOverride>? Clone(List<GuiNodeOverride>? source)
        {
            if (source == null || source.Count == 0) return null;
            var copy = new List<GuiNodeOverride>(source.Count);
            foreach (GuiNodeOverride patch in source)
            {
                if (patch != null) copy.Add(patch.Clone());
            }
            return copy.Count == 0 ? null : copy;
        }
    }

    /// <summary>把节点插入父容器（Do/Undo 都保留同一个节点对象 —— 选中引用、映射表不会失效）。</summary>
    public sealed class GuiInsertNodeCommand : IGuiCommand
    {
        private readonly GuiNodeData _parent;
        private readonly GuiNodeData _node;
        private readonly int _index;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change => GuiChangeKind.Structure;

        /// <summary>创建插入命令。</summary>
        public GuiInsertNodeCommand(string name, GuiNodeData parent, GuiNodeData node, int index)
        {
            Name = name;
            _parent = parent;
            _node = node;
            _index = index;
        }

        /// <inheritdoc/>
        public void Do()
        {
            _parent.Children ??= new List<GuiNodeData>();
            _parent.Children.Remove(_node);
            int index = Math.Clamp(_index, 0, _parent.Children.Count);
            _parent.Children.Insert(index, _node);
        }

        /// <inheritdoc/>
        public void Undo() => _parent.Children?.Remove(_node);
    }

    /// <summary>从父容器移除节点（记住原索引，撤销时插回同一位置）。</summary>
    public sealed class GuiRemoveNodeCommand : IGuiCommand
    {
        private readonly GuiNodeData _parent;
        private readonly GuiNodeData _node;
        private int _index;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change => GuiChangeKind.Structure;

        /// <summary>创建移除命令。</summary>
        public GuiRemoveNodeCommand(string name, GuiNodeData parent, GuiNodeData node, int index)
        {
            Name = name;
            _parent = parent;
            _node = node;
            _index = index;
        }

        /// <inheritdoc/>
        public void Do()
        {
            _index = _parent.Children?.IndexOf(_node) ?? _index;
            _parent.Children?.Remove(_node);
        }

        /// <inheritdoc/>
        public void Undo()
        {
            _parent.Children ??= new List<GuiNodeData>();
            _parent.Children.Remove(_node);
            _parent.Children.Insert(Math.Clamp(_index, 0, _parent.Children.Count), _node);
        }
    }

    /// <summary>同级重排（上移/下移/置顶/置底）。</summary>
    public sealed class GuiReorderNodeCommand : IGuiCommand
    {
        private readonly GuiNodeData _parent;
        private readonly GuiNodeData _node;
        private readonly int _from;
        private readonly int _to;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change => GuiChangeKind.Structure;

        /// <summary>创建重排命令。</summary>
        public GuiReorderNodeCommand(string name, GuiNodeData parent, GuiNodeData node, int from, int to)
        {
            Name = name;
            _parent = parent;
            _node = node;
            _from = from;
            _to = to;
        }

        /// <inheritdoc/>
        public void Do() => Move(_to);

        /// <inheritdoc/>
        public void Undo() => Move(_from);

        private void Move(int target)
        {
            if (_parent.Children == null) return;
            int index = _parent.Children.IndexOf(_node);
            if (index < 0) return;
            target = Math.Clamp(target, 0, _parent.Children.Count - 1);
            if (target == index) return;
            _parent.Children.RemoveAt(index);
            _parent.Children.Insert(target, _node);
        }
    }

    /// <summary>
    /// 跨容器移动控件（拖拽换父）：记录"从哪个父的哪个位置/坐标"到"哪个父的哪个位置/坐标"。
    /// <para>Do/Undo 都先把节点从两个父里摘掉再插入目标位置，保证即使中间被手工挪过也不会重复/丢失。</para>
    /// </summary>
    public sealed class GuiReparentNodeCommand : IGuiCommand
    {
        private readonly GuiNodeData _node;
        private readonly GuiNodeData _fromParent;
        private readonly GuiNodeData _toParent;
        private readonly int _fromIndex;
        private readonly int _toIndex;
        private readonly Microsoft.Xna.Framework.Point _fromPos;
        private readonly Microsoft.Xna.Framework.Point _toPos;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change => GuiChangeKind.Structure;

        /// <summary>创建换父命令。</summary>
        public GuiReparentNodeCommand(string name, GuiNodeData node,
            GuiNodeData fromParent, int fromIndex, Microsoft.Xna.Framework.Point fromPos,
            GuiNodeData toParent, int toIndex, Microsoft.Xna.Framework.Point toPos)
        {
            Name = name;
            _node = node;
            _fromParent = fromParent;
            _toParent = toParent;
            _fromIndex = fromIndex;
            _toIndex = toIndex;
            _fromPos = fromPos;
            _toPos = toPos;
        }

        /// <inheritdoc/>
        public void Do() => Move(_toParent, _toIndex, _toPos);

        /// <inheritdoc/>
        public void Undo() => Move(_fromParent, _fromIndex, _fromPos);

        private void Move(GuiNodeData parent, int index, Microsoft.Xna.Framework.Point pos)
        {
            _fromParent.Children?.Remove(_node);
            _toParent.Children?.Remove(_node);
            parent.Children ??= new List<GuiNodeData>();
            int clamped = Math.Clamp(index, 0, parent.Children.Count);
            parent.Children.Insert(clamped, _node);
            _node.X = pos.X;
            _node.Y = pos.Y;
        }
    }

    /// <summary>把多条命令作为一个撤销单元（多选删除/粘贴）。</summary>
    public sealed class GuiCompositeCommand : IGuiCommand
    {
        private readonly List<IGuiCommand> _commands;

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public GuiChangeKind Change { get; }

        /// <summary>创建组合命令。</summary>
        public GuiCompositeCommand(string name, List<IGuiCommand> commands, GuiChangeKind change = GuiChangeKind.Structure)
        {
            Name = name;
            _commands = commands;
            Change = change;
        }

        /// <inheritdoc/>
        public void Do()
        {
            for (int i = 0; i < _commands.Count; i++) _commands[i].Do();
        }

        /// <inheritdoc/>
        public void Undo()
        {
            for (int i = _commands.Count - 1; i >= 0; i--) _commands[i].Undo();
        }
    }
}
