using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StoneEngine.Save.Serialization
{
    /// <summary>
    /// 把 <see cref="Snapshot.SaveSnapshot"/> 序列化为 <c>world.sav</c> 二进制文件。
    /// <para>
    /// 该步骤在<b>后台线程</b>执行：<b>只读</b>快照 POCO，<b>不得</b>访问任何
    /// Node / Component / GPU 资源 / <see cref="SaveRegistry"/> 等引擎对象。
    /// 组件的 TypeId 已由采集阶段（主线程）冻结进快照，故这里无需注册表参与。
    /// </para>
    /// </summary>
    internal static class SnapshotSerializer
    {
        /// <summary>写出快照到指定路径（后台线程安全）。</summary>
        /// <param name="snapshot">快照（已完成采集、视为只读）。</param>
        /// <param name="path">目标文件路径。</param>
        /// <param name="typeTable">类型表：<b>索引即 TypeId</b>（由注册表的 KeysById 提供）。</param>
        public static void Write(Snapshot.SaveSnapshot snapshot, string path, List<string> typeTable)
        {
            using var fs = File.Create(path);
            Write(snapshot, fs, typeTable);
        }

        /// <summary>写出快照到流（后台线程安全）。</summary>
        /// <remarks>
        /// 文件尾 8 字节 = <c>'E','N','D','!'</c> + <c>uint32 CRC32</c>（小端）。
        /// CRC 覆盖<b>文件尾之前的全部字节</b>（全局头 → 覆盖块清单），由 <see cref="Crc32WriteStream"/>
        /// 边写边算，不需要二次遍历或整份拷贝。读取侧由 <see cref="SaveFileReader"/> 校验；
        /// 旧档（占位 CRC=0）按兼容路径跳过校验。
        /// </remarks>
        public static void Write(Snapshot.SaveSnapshot snapshot, Stream stream, List<string> typeTable)
        {
            using var crcStream = new Crc32WriteStream(stream);
            using var bw = new BinaryWriter(crcStream, Encoding.UTF8, leaveOpen: true);

            // 1) 头部
            var header = new SaveHeader
            {
                Version = SaveFormat.Version,
                Flags = (byte)((snapshot.Scenes.Count > 1 ? SaveFormat.FlagHasSubScenes : 0)
                              | (snapshot.Chunks.Count > 0 ? SaveFormat.FlagHasTilemap : 0)),
                CreatedUnixTime = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                PlayTimeTicks = snapshot.PlayTime.Ticks,
                SceneSectionCount = (ushort)snapshot.Scenes.Count,
                TypeTableCount = (ushort)typeTable.Count
            };
            SaveFormat.WriteHeader(bw, header);

            // 2) 元数据段
            byte[] meta = Encoding.UTF8.GetBytes(snapshot.MetadataJson ?? "{}");
            bw.Write(meta.Length);
            bw.Write(meta);

            // 3) 类型表（索引 = TypeId）
            foreach (string key in typeTable) bw.Write(key);

            // 4) 引用表
            bw.Write((ushort)Math.Min(snapshot.ReferenceTable.Count, SaveFormat.EmptyRefIndex));
            foreach (Guid g in snapshot.ReferenceTable) bw.Write(g.ToByteArray());

            // 5) 场景段
            foreach (var scene in snapshot.Scenes)
                WriteScene(bw, scene);

            // 6) 覆盖块清单
            WriteChunkManifest(bw, snapshot.Chunks);

            // 7) 文件尾：先冻结正文 CRC，再写 'END!' + CRC32（小端）
            //    注意：crcStream 仍会统计随后的文件尾字节，但此处已提前捕获 Checksum，不受影响。
            bw.Flush();
            uint checksum = crcStream.Checksum;
            bw.Write(SaveFormat.FooterMagic);
            bw.Write(checksum);
            bw.Flush();
        }

        private static void WriteScene(BinaryWriter bw, Snapshot.SnapshotScene scene)
        {
            bw.Write(scene.SceneTypeFullName);
            bw.Write(scene.Name);
            bw.Write(scene.Id);
            bw.Write(scene.TimeScale);
            bw.Write(scene.UnloadPolicy);
            bw.Write(scene.Entities.Count);

            foreach (var e in scene.Entities)
            {
                bw.Write(e.Guid.ToByteArray());
                bw.Write(e.Id);
                bw.Write(e.Name);
                bw.Write(e.Enabled);
                bw.Write(e.TimeScale);
                bw.Write(e.TimeScaleMode);
                bw.Write(e.UpdateOrder);
                bw.Write(e.ParentGuid.ToByteArray());
                bw.Write(e.NodeTypeFullName);
                bw.Write((ushort)e.SiblingIndex);
                bw.Write((ushort)e.Components.Count);

                foreach (var c in e.Components)
                {
                    bw.Write(c.TypeId);              // 采集阶段已冻结
                    bw.Write(c.Payload.Length);
                    bw.Write(c.Payload);
                }
            }
        }

        private static void WriteChunkManifest(BinaryWriter bw, List<Snapshot.SnapshotChunk> chunks)
        {
            bw.Write(chunks.Count);
            foreach (var c in chunks)
            {
                bw.Write(c.LayerIndex);
                bw.Write(c.ChunkX);
                bw.Write(c.ChunkY);
                bw.Write(c.Width);
                bw.Write(c.Height);
                bool hasData = c.Gids != null;
                bw.Write(hasData);
                if (hasData)
                {
                    byte[] bytes = new byte[c.Gids!.Length * 2];
                    Buffer.BlockCopy(c.Gids, 0, bytes, 0, bytes.Length);
                    bw.Write(bytes);
                }
            }
        }
    }
}
