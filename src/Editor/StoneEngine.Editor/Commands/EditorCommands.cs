using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor.Commands
{
    /// <summary>编辑器撤销/重做命令。</summary>
    public interface IEditorCommand
    {
        /// <summary>命令名（菜单元数据）。</summary>
        string Name { get; }

        /// <summary>执行（进栈时调用一次；若变更已先行应用用 <see cref="CommandStack.Push"/>）。</summary>
        void Do();

        /// <summary>撤销。</summary>
        void Undo();
    }

    /// <summary>命令栈（LIFO）。</summary>
    public sealed class CommandStack
    {
        private readonly Stack<IEditorCommand> _undo = new();
        private readonly Stack<IEditorCommand> _redo = new();

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;

        /// <summary>下一条会被撤销的命令（无则 null；用于按命令类别刷新界面）。</summary>
        public IEditorCommand? NextUndo => _undo.Count > 0 ? _undo.Peek() : null;

        /// <summary>下一条会被重做的命令（无则 null）。</summary>
        public IEditorCommand? NextRedo => _redo.Count > 0 ? _redo.Peek() : null;

        /// <summary>执行并进栈。</summary>
        public void Execute(IEditorCommand command)
        {
            command.Do();
            _undo.Push(command);
            _redo.Clear();
        }

        /// <summary>变更已先行应用时直接进栈（不重放 Do）。</summary>
        public void Push(IEditorCommand command)
        {
            _undo.Push(command);
            _redo.Clear();
        }

        public void Undo()
        {
            if (_undo.Count == 0) return;
            var cmd = _undo.Pop();
            cmd.Undo();
            _redo.Push(cmd);
        }

        public void Redo()
        {
            if (_redo.Count == 0) return;
            var cmd = _redo.Pop();
            cmd.Do();
            _undo.Push(cmd);
        }

        public void Clear() { _undo.Clear(); _redo.Clear(); }

        /// <summary>
        /// 撤销栈标签（**栈顶在前** = 下一次 Undo 会撤掉的那条）。
        /// <para>
        /// 历史面板只需要"最近若干条 + 名字"，因此按需物化（O(N)，N = 栈深，通常 &lt; 100）；
        /// 不做缓存是为了不引入"缓存与真实栈不同步"的第二份状态。
        /// </para>
        /// </summary>
        public List<string> UndoLabels
        {
            get
            {
                var labels = new List<string>(_undo.Count);
                foreach (IEditorCommand cmd in _undo) labels.Add(cmd.Name);
                return labels;
            }
        }

        /// <summary>重做栈标签（栈顶在前）。</summary>
        public List<string> RedoLabels
        {
            get
            {
                var labels = new List<string>(_redo.Count);
                foreach (IEditorCommand cmd in _redo) labels.Add(cmd.Name);
                return labels;
            }
        }
    }

    /// <summary>
    /// 结构性文档命令：记录修改前后的整份文档快照（深克隆），Do/Undo 都走「换文档 → 重建场景」。
    /// 构造时先克隆 before，再执行 <paramref name="mutate"/>（产生 after 状态），本命令假定变更
    /// 已应用，用 <see cref="CommandStack.Push"/> 入栈。
    /// </summary>
    public sealed class DocSnapshotCommand : IEditorCommand
    {
        private readonly SceneDocument _before;
        private readonly SceneDocument _after;
        private readonly Action<SceneDocument> _apply;

        public string Name { get; }

        public DocSnapshotCommand(string name, SceneDocument current, Action<SceneDocument> apply, Action mutate)
        {
            Name = name;
            _before = Clone(current);
            mutate();
            _after = Clone(current);
            _apply = apply;
        }

        public void Do() => _apply(_after);

        public void Undo() => _apply(_before);

        /// <summary>深克隆文档（经 JSON 往返，隔离引用）。</summary>
        public static SceneDocument Clone(SceneDocument doc)
        {
            return JsonSerializer.Deserialize<SceneDocument>(JsonSerializer.Serialize(doc, SceneAssetSerializer.JsonOptions), SceneAssetSerializer.JsonOptions) ?? new SceneDocument();
        }
    }

    /// <summary>单属性变更命令：把待写入值经回调应用到「文档 + 实况组件」。</summary>
    public sealed class ChangePropertyCommand : IEditorCommand
    {
        private readonly Action<object?> _applyValue;
        private readonly object? _oldValue;
        private readonly object? _newValue;

        public string Name { get; }

        public ChangePropertyCommand(string name, object? oldValue, object? newValue, Action<object?> applyValue)
        {
            Name = name;
            _oldValue = oldValue;
            _newValue = newValue;
            _applyValue = applyValue;
        }

        public void Do() => _applyValue(_newValue);

        public void Undo() => _applyValue(_oldValue);
    }

    /// <summary>
    /// 多属性变更命令：把一组 (属性名, 新值) 作为<b>一次</b>撤销单元应用。
    /// <para>
    /// 用途：一个语义动作要改多个属性时（如「移除材质」要清掉 5 个材质字段 + 关掉开关），
    /// 若逐个 <see cref="ChangePropertyCommand"/> 入栈，用户要按 N 次撤销才能回退一步。
    /// </para>
    /// </summary>
    public sealed class BatchPropertyCommand : IEditorCommand
    {
        private readonly (string Name, object? OldValue, object? NewValue)[] _items;
        private readonly Action<string, object?> _apply;

        public string Name { get; }

        public BatchPropertyCommand(string name, (string Name, object? OldValue, object? NewValue)[] items, Action<string, object?> apply)
        {
            Name = name;
            _items = items ?? Array.Empty<(string, object?, object?)>();
            _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        }

        public void Do() 
        {
            foreach (var it in _items)
            {
                _apply(it.Name, it.NewValue);
            }
        }

        public void Undo()
        {
            foreach (var it in _items)
            {
                _apply(it.Name, it.OldValue);
            }
        }
    }

    /// <summary>
    /// 图层碰撞掩码的单条编辑记录（组成<b>一个</b>撤销单元的一项）。
    /// <para>
    /// ★ 用「下标 + 层名」双标识：撤销/重做时图层可能已被增删或重排，若按下标取到的层名
    /// 与记录不符就跳过该条 —— 宁可不改，也不能把掩码写到别的层上。
    /// </para>
    /// </summary>
    public readonly record struct LayerMaskEdit(
        int LayerIndex,
        string LayerName,
        StoneEngine.Tilemap.TileLayerMask OldMask,
        StoneEngine.Tilemap.TileLayerMask NewMask);

    /// <summary>
    /// 复合命令：把若干子命令合成<b>一个</b>撤销单元。
    /// <para>Do 正序、Undo 逆序；两侧各包一次 begin/end —— 用来接编辑器的批量收口机制
    /// （<c>_colliderSyncBatchDepth</c>），保证整组**只重建一次、只落盘一次**，撤销时同理
    /// （否则"6 个属性各重建一次 + N 层掩码各重建一次"）。</para>
    /// <para>★ 子命令为空时**不触发** begin/end：空操作不该惊动收口。</para>
    /// </summary>
    public sealed class CompositeCommand : IEditorCommand
    {
        private readonly IEditorCommand[] _children;
        private readonly Action? _begin;
        private readonly Action? _end;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>子命令条数（自检断言用）。</summary>
        public int ChildCount => _children.Length;

        /// <summary>构造。</summary>
        /// <param name="name">命令名（撤销菜单显示）。</param>
        /// <param name="children">子命令（null 项被忽略；保持给定顺序 = Do 顺序）。</param>
        /// <param name="beginBatch">整组开始前回调（null 跳过）。</param>
        /// <param name="endBatch">整组结束后回调（异常路径也会调用，确保批次深度归零）。</param>
        public CompositeCommand(string name, IReadOnlyList<IEditorCommand?> children,
            Action? beginBatch = null, Action? endBatch = null)
        {
            Name = name;
            _begin = beginBatch;
            _end = endBatch;
            var list = new List<IEditorCommand>(children?.Count ?? 0);
            if (children != null)
            {
                foreach (var c in children)
                {
                    if (c != null) list.Add(c);
                }
            }
            _children = list.ToArray();
        }

        /// <inheritdoc/>
        public void Do()
        {
            if (_children.Length == 0) return;
            _begin?.Invoke();
            try
            {
                for (int i = 0; i < _children.Length; i++) _children[i].Do();
            }
            finally
            {
                _end?.Invoke();
            }
        }

        /// <inheritdoc/>
        public void Undo()
        {
            if (_children.Length == 0) return;
            _begin?.Invoke();
            try
            {
                for (int i = _children.Length - 1; i >= 0; i--) _children[i].Undo();
            }
            finally
            {
                _end?.Invoke();
            }
        }
    }

    /// <summary>
    /// 图层掩码批量命令（<b>一次</b>撤销单元）。apply 回调形如
    /// <c>(层下标, 层名, 目标掩码)</c>，由编辑器写「运行期生效掩码 + 设计期落盘值」。
    /// </summary>
    public sealed class LayerMaskBatchCommand : IEditorCommand
    {
        private readonly LayerMaskEdit[] _items;
        private readonly Action<int, string, StoneEngine.Tilemap.TileLayerMask> _apply;

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>编辑条数。</summary>
        public int Count => _items.Length;

        /// <summary>构造。</summary>
        /// <param name="name">命令名。</param>
        /// <param name="items">掩码编辑项（按层下标升序，Do 顺序）。</param>
        /// <param name="apply">写入回调。</param>
        public LayerMaskBatchCommand(string name, LayerMaskEdit[] items,
            Action<int, string, StoneEngine.Tilemap.TileLayerMask> apply)
        {
            Name = name;
            _items = items ?? Array.Empty<LayerMaskEdit>();
            _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        }

        /// <inheritdoc/>
        public void Do()
        {
            foreach (var it in _items) _apply(it.LayerIndex, it.LayerName, it.NewMask);
            SpriteBatch sb;
        }

        /// <inheritdoc/>
        public void Undo()
        {
            for (int i = _items.Length - 1; i >= 0; i--)
                _apply(_items[i].LayerIndex, _items[i].LayerName, _items[i].OldMask);
        }
    }
}