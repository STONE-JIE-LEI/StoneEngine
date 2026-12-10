using System;
using System.Collections.Generic;
using StoneEngine.Editor.Commands;
using StoneEngine.Tilemap;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>一次瓦片绘制 = 一个撤销单元</b>（一次笔画 / 一次油漆桶 / 一次擦除）。
    /// <para>
    /// 与 <see cref="DocSnapshotCommand"/> 的关键差别：瓦片数据不在场景文档里（属于 <c>.setmx</c> 资产），
    /// 所以本命令<b>只写实况 <see cref="TileMap"/></b>、<b>不重建场景</b> —— 撤销/重做是精确的 O(改动格数) 操作。
    /// </para>
    /// <para>
    /// 实况实例通过 <c>resolve</c> 委托<b>每次执行时解析</b>：期间可能发生过场景重建
    /// （撤销别的文档命令 / 进退 Play），解析不到就静默跳过（未保存改动由 <see cref="TileEditJournal"/>
    /// 在重建后补上，不会丢）。
    /// </para>
    /// </summary>
    public sealed class TileEditCommand : IEditorCommand
    {
        private readonly TileCellChange[] _changes;
        private readonly Func<TileMap?> _resolve;
        private readonly TileEditJournal? _journal;
        private readonly Guid _nodeGuid;

        /// <summary>命令名（撤销菜单显示用）。</summary>
        public string Name { get; }

        /// <summary>改动格数。</summary>
        public int CellCount => _changes.Length;

        /// <summary>构造。</summary>
        /// <param name="name">命令名。</param>
        /// <param name="changes">改动集合（含前后 GID）。</param>
        /// <param name="resolve">实况地图解析委托（每次 Do/Undo 调用）。</param>
        /// <param name="journal">未保存改动日志（可为 null；给出时 Do/Undo 会同步它）。</param>
        /// <param name="nodeGuid">节点 Guid（同步日志用）。</param>
        public TileEditCommand(string name, IEnumerable<TileCellChange> changes, Func<TileMap?> resolve,
            TileEditJournal? journal = null, Guid nodeGuid = default)
        {
            Name = string.IsNullOrEmpty(name) ? "绘制瓦片" : name;
            _changes = changes is TileCellChange[] arr ? arr
                : new List<TileCellChange>(changes ?? Array.Empty<TileCellChange>()).ToArray();
            _resolve = resolve ?? (() => null);
            _journal = journal;
            _nodeGuid = nodeGuid;
        }

        /// <inheritdoc/>
        public void Do() => Apply(useNew: true);

        /// <inheritdoc/>
        public void Undo() => Apply(useNew: false);

        private void Apply(bool useNew)
        {
            var map = _resolve();
            if (map?.Data == null) return;   // 实况不在：场景重建后由日志回放补齐
            foreach (var c in _changes)
            {
                int gid = useNew ? c.NewGid : c.OldGid;
                map.SetTile(c.LayerIndex, c.X, c.Y, gid);
                // 日志要跟着走：否则场景重建后会把"已撤销的旧值"当成待保存改动重放回去
                if (_journal != null) _journal.Mark(_nodeGuid, c.LayerIndex, c.X, c.Y, gid);
            }
        }
    }
}
