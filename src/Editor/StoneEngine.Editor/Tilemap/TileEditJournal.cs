using System;
using System.Collections.Generic;
using StoneEngine.Tilemap;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>一次瓦片改动</b>：撤销命令与脏格日志共用的最小单元。
    /// </summary>
    /// <param name="LayerIndex">图层索引。</param>
    /// <param name="X">列。</param>
    /// <param name="Y">行。</param>
    /// <param name="OldGid">改动前的 GID。</param>
    /// <param name="NewGid">改动后的 GID。</param>
    public readonly record struct TileCellChange(int LayerIndex, int X, int Y, int OldGid, int NewGid);

    /// <summary>
    /// <b>未保存瓦片改动的日志</b>（按节点 Guid 记录脏格 → 当前 GID）。
    /// <para>
    /// 存在理由：瓦片数据不在 <c>.scene.json</c> 里（它属于 <c>.setmx</c> 资产），而编辑器随时会
    /// <b>重建实况场景</b>（撤销/重做走 <c>DocSnapshotCommand</c>、进/退 Play、冻结解冻、重载场景）——
    /// 每次重建都会用资产字节重新 <c>SetData</c>，未保存的绘制就没了。本日志保证这些改动"活下来"。
    /// </para>
    /// <para>
    /// 重放判据：<b>实况实例引用变化</b>（<see cref="SyncToLive"/>），因此不依赖任何场景构建时序，
    /// 任何重建路径都被覆盖。保存到资产成功后 <see cref="Clear"/>，此时资产本身即权威状态。
    /// </para>
    /// </summary>
    public sealed class TileEditJournal
    {
        private readonly Dictionary<Guid, Dictionary<(int Layer, int X, int Y), int>> _pending = new();
        private readonly Dictionary<Guid, TileMap> _synced = new();

        /// <summary>该节点是否有未保存改动。</summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        public bool IsDirty(Guid nodeGuid)
            => _pending.TryGetValue(nodeGuid, out var cells) && cells.Count > 0;

        /// <summary>该节点的未保存脏格数（状态栏显示用）。</summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        public int DirtyCellCount(Guid nodeGuid)
            => _pending.TryGetValue(nodeGuid, out var cells) ? cells.Count : 0;

        /// <summary>全部有未保存改动的节点数（退出提示用）。</summary>
        public int DirtyNodeCount
        {
            get
            {
                int n = 0;
                foreach (var kv in _pending) if (kv.Value.Count > 0) n++;
                return n;
            }
        }

        /// <summary>有未保存改动的节点 Guid 列表（每帧回放用；返回快照，可安全枚举）。</summary>
        public IReadOnlyList<Guid> DirtyNodes
        {
            get
            {
                var list = new List<Guid>();
                foreach (var kv in _pending) if (kv.Value.Count > 0) list.Add(kv.Key);
                return list;
            }
        }

        /// <summary>某节点的脏格只读视图（键 = (层, 列, 行)）。</summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        public IReadOnlyDictionary<(int Layer, int X, int Y), int> Cells(Guid nodeGuid)
            => _pending.TryGetValue(nodeGuid, out var cells)
                ? cells
                : (IReadOnlyDictionary<(int Layer, int X, int Y), int>)EmptyCells;

        private static readonly Dictionary<(int Layer, int X, int Y), int> EmptyCells = new();

        /// <summary>记录单格改动（值为该格<b>当前</b> GID）。</summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="x">列。</param>
        /// <param name="y">行。</param>
        /// <param name="gid">当前 GID。</param>
        public void Mark(Guid nodeGuid, int layerIndex, int x, int y, int gid)
        {
            if (!_pending.TryGetValue(nodeGuid, out var cells))
            {
                cells = new Dictionary<(int, int, int), int>();
                _pending[nodeGuid] = cells;
            }
            cells[(layerIndex, x, y)] = gid;
        }

        /// <summary>批量记录（取每条改动的 <see cref="TileCellChange.NewGid"/>）。</summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        /// <param name="changes">改动集合。</param>
        public void MarkMany(Guid nodeGuid, IEnumerable<TileCellChange> changes)
        {
            foreach (var c in changes) Mark(nodeGuid, c.LayerIndex, c.X, c.Y, c.NewGid);
        }

        /// <summary>清空某节点的脏格（保存成功 / 放弃改动）。</summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        public void Clear(Guid nodeGuid)
        {
            if (_pending.TryGetValue(nodeGuid, out var cells)) cells.Clear();
        }

        /// <summary>彻底忘记某节点（节点被删除）。</summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        public void Forget(Guid nodeGuid)
        {
            _pending.Remove(nodeGuid);
            _synced.Remove(nodeGuid);
        }

        /// <summary>清空全部（换工程/关场景）。</summary>
        public void ClearAll()
        {
            _pending.Clear();
            _synced.Clear();
        }

        /// <summary>
        /// 让某节点下一次 <see cref="SyncToLive"/> 强制重放（例如刚做过 <c>SetData</c>）。
        /// </summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        public void Invalidate(Guid nodeGuid) => _synced.Remove(nodeGuid);

        /// <summary>
        /// 若实况实例与上次不同（场景重建/进 Play/冻结解冻），把脏格重放到它上面。
        /// </summary>
        /// <param name="nodeGuid">节点 Guid。</param>
        /// <param name="live">当前实况瓦片地图（节点不存在时为 null）。</param>
        /// <returns>是否真的发生了重放。</returns>
        public bool SyncToLive(Guid nodeGuid, TileMap? live)
        {
            if (live == null)
            {
                _synced.Remove(nodeGuid);
                return false;
            }
            if (_synced.TryGetValue(nodeGuid, out var prev) && ReferenceEquals(prev, live))
                return false;   // 同一实例：无需重放
            // ★ 资产尚未装载时不记录实例 ⇒ 下一帧重试（记录了就永远不会再重放，改动会丢）
            if (live.Data == null) return false;
            _synced[nodeGuid] = live;

            if (!_pending.TryGetValue(nodeGuid, out var cells) || cells.Count == 0) return false;

            foreach (var kv in cells)
                live.SetTile(kv.Key.Layer, kv.Key.X, kv.Key.Y, kv.Value);
            return true;
        }
    }
}
