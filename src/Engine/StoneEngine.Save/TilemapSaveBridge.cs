using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Save.Snapshot;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Chunking;
using System.Collections.Generic;

namespace StoneEngine.Save
{
    /// <summary>
    /// Tilemap 存档桥接：把 Tilemap 的「覆盖块（地图修改增量）」纳入统一存档
    /// （<c>world.sav</c> 的 Tilemap 段 + 清单），并在加载时写回槽位覆盖块目录。
    /// <para>
    /// <b>为什么要把块数据放进 world.sav</b>：槽位目录里的 <c>.chunk</c> 文件是<b>工作副本</b> ——
    /// 游玩期间玩家继续改块会不断刷新它，因此"存档后再玩一会儿"就会污染上一次存档的地图状态。
    /// 把存档时刻的完整增量写进 <c>world.sav</c>，读档时再写回目录，才能保证
    /// <b>每个存档槽的地图状态自包含且可重现</b>。
    /// </para>
    /// <para>
    /// 加载时写回目录（而不是只塞进内存）是必要的：流式加载在块卸载后重载、
    /// 以及下次 <c>TileMap.SetData</c> 触发的 <c>LoadOverrides</c>，都是从该目录读取的。
    /// </para>
    /// <para>
    /// <see cref="IsDerivedNode"/> 仅为兼容保留；派生节点判定的权威实现已移至
    /// <see cref="Components.DerivedNodeTag.IsDerived"/>（公开、可被验证工具直接引用）。
    /// </para>
    /// </summary>
    internal static class TilemapSaveBridge
    {
        /// <summary>
        /// 采集场景中所有 TileMap 的覆盖块到快照，并把其存档目录指向槽位 chunks 目录。
        /// </summary>
        /// <param name="scene">场景（可为 null）。</param>
        /// <param name="snapshot">目标快照。</param>
        /// <param name="chunksDir">槽位 chunks 目录。</param>
        public static void CollectChunks(Scene? scene, SaveSnapshot snapshot, string chunksDir)
        {
            if (scene == null) return;

            foreach (Node node in scene.Nodes.GetNodes())
            {
                if (node is not TileMap map || map.Chunks == null) continue;

                // 兜底：正常情况下进入场景时就该指向本槽位；这里再确认一次（幂等）
                map.SetSaveDirectory(chunksDir);

                foreach (ChunkOverride o in map.Chunks.CaptureOverrides())
                {
                    snapshot.Chunks.Add(new SnapshotChunk
                    {
                        LayerIndex = o.LayerIndex,
                        ChunkX = o.ChunkX,
                        ChunkY = o.ChunkY,
                        Width = o.Width,
                        Height = o.Height,
                        Gids = o.Gids
                    });
                }
            }
        }

        /// <summary>
        /// 加载时把存档中的覆盖块应用到场景的 Tilemap：写入槽位覆盖块目录（供流式按需读取）
        /// 并应用到内存网格。
        /// </summary>
        /// <param name="read">读出的存档。</param>
        /// <param name="scene">目标场景。</param>
        /// <param name="chunksDir">本槽位的 chunks 目录。</param>
        /// <returns>实际应用的块数。</returns>
        public static int ApplyChunks(Serialization.SaveFileReader read, Scene? scene, string chunksDir)
        {
            if (scene == null || read.Chunks.Count == 0) return 0;

            var overrides = new List<ChunkOverride>(read.Chunks.Count);
            foreach (Serialization.ReadChunk rc in read.Chunks)
            {
                overrides.Add(new ChunkOverride
                {
                    LayerIndex = rc.LayerIndex,
                    ChunkX = rc.ChunkX,
                    ChunkY = rc.ChunkY,
                    Width = rc.Width,
                    Height = rc.Height,
                    Gids = rc.Gids
                });
            }

            int applied = 0;
            foreach (Node node in scene.Nodes.GetNodes())
            {
                if (node is not TileMap map || map.Chunks == null) continue;
                map.SetSaveDirectory(chunksDir);
                applied += map.Chunks.ApplyOverrides(overrides);
            }
            return applied;
        }

        /// <summary>
        /// 判断节点是否为 Tilemap 功能组件生成的派生产物（不入档）。
        /// <para>
        /// 委托给 <see cref="Components.DerivedNodeTag.IsDerived"/>——判定规则的权威实现在标签本体，
        /// 以便 Save 之外的验证工具（<c>StoneEngine.Scaffold</c>）也能直接复用。
        /// </para>
        /// </summary>
        /// <param name="node">待判定节点。</param>
        /// <returns>true 表示派生节点，采集时应跳过。</returns>
        public static bool IsDerivedNode(Node node) => Components.DerivedNodeTag.IsDerived(node);
    }
}
