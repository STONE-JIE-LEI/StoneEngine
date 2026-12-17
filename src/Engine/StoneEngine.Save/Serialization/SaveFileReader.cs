using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace StoneEngine.Save.Serialization
{
    /// <summary>读出的实体记录（含组件负载定位，供两阶段回填重用）。</summary>
    internal sealed class ReadEntity
    {
        public Guid Guid;
        public long Id;
        public string Name = string.Empty;
        public bool Enabled;
        public float TimeScale;
        public byte TimeScaleMode;
        public int UpdateOrder;
        public Guid ParentGuid;
        public string NodeTypeFullName = string.Empty;
        public int SiblingIndex;
        public List<ReadComponent> Components { get; } = new();
    }

    /// <summary>
    /// 读出的组件记录。
    /// <para>
    /// 负载有<b>两种</b>承载方式，取决于读取模式：
    /// <list type="bullet">
    /// <item><b>缓冲模式</b>（<see cref="SaveFileReader.Read(string)"/>）：<see cref="Payload"/> 持有拷贝；</item>
    /// <item><b>流式模式</b>（<see cref="SaveFileReader.Open"/>）：只记 <see cref="PayloadOffset"/>/<see cref="PayloadLength"/>，
    ///       回填时按偏移 seek 读取（<b>非内存切片</b>），避免整档在内存中再复制一份。</item>
    /// </list>
    /// </para>
    /// </summary>
    internal sealed class ReadComponent
    {
        public ushort TypeId;
        public string TypeKey = string.Empty;

        /// <summary>缓冲模式下的负载拷贝；流式模式为空数组。</summary>
        public byte[] Payload = Array.Empty<byte>();

        /// <summary>流式模式下负载在文件中的起始偏移。</summary>
        public long PayloadOffset;

        /// <summary>负载字节数（两种模式均有效）。</summary>
        public int PayloadLength;
    }

    /// <summary>读出的场景段。</summary>
    internal sealed class ReadScene
    {
        public string SceneTypeFullName = string.Empty;
        public string Name = string.Empty;
        public long Id;
        public float TimeScale;
        public byte UnloadPolicy;
        public List<ReadEntity> Entities { get; } = new();
    }

    /// <summary>读出的覆盖块记录。</summary>
    internal sealed class ReadChunk
    {
        public int LayerIndex;
        public int ChunkX;
        public int ChunkY;
        public ushort Width;
        public ushort Height;
        public ushort[]? Gids;
    }

    /// <summary>
    /// <c>world.sav</c> 读取器：把文件解析为托管读取模型（不做任何引擎对象操作）。
    /// 后台/主线程均可调用；解析完成后由反序列化器在主线程建实体、回填引用。
    /// <para>
    /// <b>两种打开方式</b>：
    /// <list type="bullet">
    /// <item><see cref="Read(string)"/> —— 一次性读完即关闭文件，组件负载拷入内存；适合只读诊断（如枚举实体 Guid）。</item>
    /// <item><see cref="Open(string)"/> —— 保持文件流打开至 <see cref="Dispose"/>，组件负载<b>只在回填时按需 seek 读取</b>；
    ///       加载路径应使用它（内存占用与存档大小解耦）。</item>
    /// </list>
    /// </para>
    /// </summary>
    internal sealed class SaveFileReader : IDisposable
    {
        /// <summary>流式模式下保持打开的文件流；缓冲模式为 null。</summary>
        private Stream? _stream;

        /// <summary>是否为缓冲模式（负载已拷入内存）。</summary>
        private bool _buffered = true;

        /// <summary>文件全局版本（迁移管道逐级推进）。</summary>
        public byte Version { get; internal set; }

        /// <summary>是否处于流式模式（负载按偏移 seek 读取）。</summary>
        public bool IsStreaming => !_buffered;

        /// <summary>头 Flags。</summary>
        public byte Flags { get; private set; }

        /// <summary>元数据 JSON。</summary>
        public string MetadataJson { get; private set; } = "{}";

        /// <summary>游玩时长。</summary>
        public TimeSpan PlayTime { get; private set; }

        /// <summary>引用表（Guid 按索引）。</summary>
        public Guid[] ReferenceTable { get; private set; } = Array.Empty<Guid>();

        /// <summary>类型表：TypeId → 类型键。</summary>
        public Dictionary<ushort, string> TypeTable { get; } = new();

        /// <summary>场景段。</summary>
        public List<ReadScene> Scenes { get; } = new();

        /// <summary>覆盖块清单。</summary>
        public List<ReadChunk> Chunks { get; } = new();

        /// <summary>缓冲模式读取（读完即关闭文件；负载拷入内存）。</summary>
        public static SaveFileReader Read(string path)
        {
            using var fs = File.OpenRead(path);
            return ReadCore(fs, buffered: true);
        }

        /// <summary>缓冲模式读取（负载拷入内存；不接管传入流的生命周期）。</summary>
        public static SaveFileReader Read(Stream stream) => ReadCore(stream, buffered: true);

        /// <summary>
        /// 流式模式打开：保持文件流打开直到 <see cref="Dispose"/>，组件负载只记偏移。
        /// 调用方必须 <c>using</c>（或用完显式 <see cref="Dispose"/>），否则文件句柄泄漏。
        /// </summary>
        public static SaveFileReader Open(string path)
        {
            var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                return ReadCore(fs, buffered: false);
            }
            catch
            {
                fs.Dispose();
                throw;
            }
        }

        private static SaveFileReader ReadCore(Stream stream, bool buffered)
        {
            var r = new SaveFileReader
            {
                _buffered = buffered,
                _stream = buffered ? null : stream
            };
            using var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            r.ReadInternal(br);
            r.VerifyFooter(stream);
            return r;
        }

        /// <summary>
        /// 文件尾校验（'END!' 魔数 + CRC32）：唯一校验点。
        /// <para>
        /// 兼容规则：旧档（本次校验启用前写出）文件尾的 CRC 字段恒为 0 ⇒ 视为「未保护旧档」跳过 CRC 比对，
        /// 但仍校验魔数与文件长度匹配。新档 CRC ≠ 0 ⇒ 重算正文 CRC 并严格比对。
        /// 非可寻址流（不可回读）无法校验，直接放行。
        /// </para>
        /// </summary>
        private void VerifyFooter(Stream stream)
        {
            if (!stream.CanSeek) return;

            long contentEnd = stream.Position;
            long footerPos = stream.Length - 8;
            if (footerPos < SaveFormat.HeaderSize || contentEnd != footerPos)
            {
                throw new InvalidDataException(
                    $"[Save] 存档文件尾缺失或内容长度不匹配（解析止于 {contentEnd}，文件长 {stream.Length}），文件可能被截断或损坏。");
            }

            Span<byte> footer = stackalloc byte[8];
            stream.Position = footerPos;
            int read = 0;
            while (read < footer.Length)
            {
                int n = stream.Read(footer.Slice(read));
                if (n <= 0) throw new InvalidDataException("[Save] 读取存档文件尾失败（文件被截断）。");
                read += n;
            }

            for (int i = 0; i < 4; i++)
            {
                if (footer[i] != SaveFormat.FooterMagic[i])
                {
                    stream.Position = contentEnd;
                    throw new InvalidDataException("[Save] 存档文件尾魔数不匹配（期望 'END!'），文件可能损坏。");
                }
            }

            uint stored = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(footer.Slice(4, 4));

            if (stored != 0)
            {
                // 重算正文 CRC：从 0 读至文件尾起点。
                byte[] buffer = new byte[64 * 1024];
                stream.Position = 0;
                uint state = Crc32.Initial;
                long remaining = footerPos;
                while (remaining > 0)
                {
                    int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                    if (n <= 0) throw new InvalidDataException("[Save] 重算存档 CRC 时读取中断（文件被截断）。");
                    state = Crc32.Update(state, buffer.AsSpan(0, n));
                    remaining -= n;
                }
                uint actual = Crc32.Finish(state);
                if (actual != stored)
                {
                    throw new InvalidDataException(
                        $"[Save] 存档完整性校验失败（CRC32 不匹配：记录 0x{stored:X8}，实际 0x{actual:X8}），文件可能损坏。");
                }
            }

            stream.Position = contentEnd;
        }

        /// <summary>
        /// 为组件负载开启一个读取视图。
        /// <para>优先使用内存中的负载（迁移管道改写后的新负载 / 缓冲模式的拷贝）；
        /// 否则流式模式返回定位到负载起点的<b>有界子流</b>（不拥有底层文件流，Dispose 不会关闭文件）。</para>
        /// </summary>
        /// <param name="component">组件记录。</param>
        /// <returns>只读负载流（调用方负责 Dispose；不会关闭底层文件流）。</returns>
        public Stream OpenPayload(ReadComponent component)
        {
            // 迁移管道改写过的负载驻留内存（偏移已失效），必须优先于流式偏移
            if (component.Payload.Length > 0)
                return new MemoryStream(component.Payload, writable: false);

            if (_buffered)
                return new MemoryStream(component.Payload, writable: false);

            if (_stream == null)
                throw new InvalidOperationException("[Save] 读取器已释放，无法再读取组件负载。");
            return new FileSubStream(_stream, component.PayloadOffset, component.PayloadLength);
        }

        /// <summary>
        /// 把全部组件负载从流式（按偏移 seek）晋升为缓冲（拷入内存）。
        /// 由迁移管道在首次需要改写负载字节时调用——迁移只发生在旧档上，属于一次性成本，
        /// 当前版本的存档保持流式加载不受影响。
        /// </summary>
        internal void PromoteToBuffered()
        {
            if (_buffered || _stream == null) return;
            foreach (ReadScene scene in Scenes)
            {
                foreach (ReadEntity entity in scene.Entities)
                {
                    foreach (ReadComponent rc in entity.Components)
                    {
                        if (rc.Payload.Length > 0 || rc.PayloadLength <= 0) continue;
                        _stream.Seek(rc.PayloadOffset, SeekOrigin.Begin);
                        rc.Payload = new byte[rc.PayloadLength];
                        int read = 0;
                        while (read < rc.PayloadLength)
                        {
                            int n = _stream.Read(rc.Payload, read, rc.PayloadLength - read);
                            if (n <= 0) throw new EndOfStreamException($"[Save] 读取组件负载失败（偏移 {rc.PayloadOffset}，长度 {rc.PayloadLength}）。");
                            read += n;
                        }
                    }
                }
            }
        }

        /// <summary>迁移管道用：按类型键改写组件负载（自动晋升缓冲），返回改写数。</summary>
        internal int RewriteComponentPayloads(string typeKey, Func<byte[], byte[]> rewriter)
        {
            if (rewriter == null) throw new ArgumentNullException(nameof(rewriter));
            PromoteToBuffered();
            int count = 0;
            foreach (ReadScene scene in Scenes)
            {
                foreach (ReadEntity entity in scene.Entities)
                {
                    foreach (ReadComponent rc in entity.Components)
                    {
                        if (!string.Equals(rc.TypeKey, typeKey, StringComparison.Ordinal)) continue;
                        byte[]? replacement = rewriter(rc.Payload);
                        if (replacement == null) continue;   // null = 原样保留
                        rc.Payload = replacement;
                        rc.PayloadLength = replacement.Length;
                        count++;
                    }
                }
            }
            return count;
        }

        /// <summary>迁移管道用：重命名组件类型键（类型表 + 已解析记录同步），返回影响组件数。</summary>
        internal int RenameTypeKey(string oldKey, string newKey)
        {
            if (string.IsNullOrEmpty(oldKey) || string.IsNullOrEmpty(newKey)) return 0;
            int touched = 0;
            foreach (var kv in TypeTable)
            {
                if (string.Equals(kv.Value, oldKey, StringComparison.Ordinal))
                    TypeTable[kv.Key] = newKey;
            }
            foreach (ReadScene scene in Scenes)
            {
                foreach (ReadEntity entity in scene.Entities)
                {
                    foreach (ReadComponent rc in entity.Components)
                    {
                        if (!string.Equals(rc.TypeKey, oldKey, StringComparison.Ordinal)) continue;
                        rc.TypeKey = newKey;
                        touched++;
                    }
                }
            }
            return touched;
        }

        /// <summary>迁移管道用：改写元数据段 JSON。</summary>
        internal void SetMetadataJson(string json) => MetadataJson = json ?? "{}";

        private void ReadInternal(BinaryReader br)
        {
            var header = SaveFormat.ReadHeader(br);
            Version = header.Version;
            Flags = header.Flags;
            PlayTime = TimeSpan.FromTicks(header.PlayTimeTicks);

            if (Version > SaveFormat.Version)
                throw new InvalidDataException($"[Save] 存档版本（{Version}）高于当前引擎支持（{SaveFormat.Version}）。");
            // 注：Version 低于当前版本的判定交给迁移管道（SaveMigrationPipeline.Apply）——
            // 有注册迁移则逐级升级，缺迁移才报错。这里不再用 MinSupportedVersion 硬拦截。

            // 元数据
            int metaLen = br.ReadInt32();
            MetadataJson = Encoding.UTF8.GetString(br.ReadBytes(metaLen));

            // 类型表
            for (int i = 0; i < header.TypeTableCount; i++)
                TypeTable[(ushort)i] = br.ReadString();

            // 引用表
            int refCount = br.ReadUInt16();
            var refs = new Guid[refCount];
            for (int i = 0; i < refCount; i++) refs[i] = new Guid(br.ReadBytes(16));
            ReferenceTable = refs;

            // 场景段
            for (int s = 0; s < header.SceneSectionCount; s++)
                Scenes.Add(ReadScene(br));

            // 覆盖块清单
            int chunkCount = br.ReadInt32();
            for (int i = 0; i < chunkCount; i++)
                Chunks.Add(ReadChunk(br));

            // 文件尾（'END!' + CRC32）由 ReadCore → VerifyFooter 统一校验（解析阶段不读文件尾）。
        }

        private ReadScene ReadScene(BinaryReader br)
        {
            var scene = new ReadScene
            {
                SceneTypeFullName = br.ReadString(),
                Name = br.ReadString(),
                Id = br.ReadInt64(),
                TimeScale = br.ReadSingle(),
                UnloadPolicy = br.ReadByte()
            };
            int entityCount = br.ReadInt32();
            for (int i = 0; i < entityCount; i++)
                scene.Entities.Add(ReadEntity(br));
            return scene;
        }

        private ReadEntity ReadEntity(BinaryReader br)
        {
            var e = new ReadEntity
            {
                Guid = new Guid(br.ReadBytes(16)),
                Id = br.ReadInt64(),
                Name = br.ReadString(),
                Enabled = br.ReadBoolean(),
                TimeScale = br.ReadSingle(),
                TimeScaleMode = br.ReadByte(),
                UpdateOrder = br.ReadInt32(),
                ParentGuid = new Guid(br.ReadBytes(16)),
                NodeTypeFullName = br.ReadString(),
                SiblingIndex = br.ReadUInt16()
            };
            int compCount = br.ReadUInt16();
            for (int i = 0; i < compCount; i++)
            {
                ushort typeId = br.ReadUInt16();
                int len = br.ReadInt32();

                var rc = new ReadComponent
                {
                    TypeId = typeId,
                    TypeKey = TypeTable.TryGetValue(typeId, out var k) ? k : string.Empty,
                    PayloadLength = len,
                    PayloadOffset = br.BaseStream.Position
                };

                if (_buffered)
                {
                    rc.Payload = br.ReadBytes(len);
                }
                else
                {
                    // 流式：跳过负载，稍后按偏移 seek 读取，避免整档在内存中复制
                    br.BaseStream.Position += len;
                }

                e.Components.Add(rc);
            }
            return e;
        }

        private static ReadChunk ReadChunk(BinaryReader br)
        {
            var c = new ReadChunk
            {
                LayerIndex = br.ReadInt32(),
                ChunkX = br.ReadInt32(),
                ChunkY = br.ReadInt32(),
                Width = br.ReadUInt16(),
                Height = br.ReadUInt16()
            };
            bool hasData = br.ReadBoolean();
            if (hasData)
            {
                int count = c.Width * c.Height;
                byte[] bytes = br.ReadBytes(count * 2);
                c.Gids = new ushort[count];
                Buffer.BlockCopy(bytes, 0, c.Gids, 0, bytes.Length);
            }
            return c;
        }

        /// <summary>释放读取器；流式模式下关闭底层文件流。</summary>
        public void Dispose()
        {
            _stream?.Dispose();
            _stream = null;
        }
    }
}
