using System;
using System.Collections.Generic;

namespace StoneEngine.Save.Snapshot
{
    /// <summary>
    /// 一次存档的完整内存快照（纯托管 POCO，生成后只读、可安全跨线程）。
    /// <para>
    /// 由主线程分帧采集（<c>SceneCapture</c>），后台线程据此写出文件。
    /// 快照内**禁止**持有任何 Node / Component / GPU 资源引用，跨对象引用一律用 Guid。
    /// </para>
    /// </summary>
    internal sealed class SaveSnapshot
    {
        /// <summary>采集时刻（UTC）。</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>累计游玩时长。</summary>
        public TimeSpan PlayTime { get; set; }

        /// <summary>游戏版本字符串。</summary>
        public string? GameVersion { get; set; }

        /// <summary>元数据 JSON（由 ISaveSystem 写入；快照本身不含 UI 语义，仅透传）。</summary>
        public string MetadataJson { get; set; } = "{}";

        /// <summary>场景段集合。</summary>
        public List<SnapshotScene> Scenes { get; } = new();

        /// <summary>引用表（Guid 按索引排列；写文件时写入 Guid Ref Table）。</summary>
        public List<Guid> ReferenceTable { get; } = new();

        /// <summary>覆盖块清单（Tilemap 段）。</summary>
        public List<SnapshotChunk> Chunks { get; } = new();
    }

    /// <summary>单个场景的快照。</summary>
    internal sealed class SnapshotScene
    {
        /// <summary>场景类型全名（反射重建用）。</summary>
        public string SceneTypeFullName { get; set; } = string.Empty;

        /// <summary>场景名。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>场景 Id。</summary>
        public long Id { get; set; }

        /// <summary>场景时间缩放。</summary>
        public float TimeScale { get; set; } = 1f;

        /// <summary>卸载策略枚举值。</summary>
        public byte UnloadPolicy { get; set; }

        /// <summary>实体记录集合。</summary>
        public List<SnapshotEntity> Entities { get; } = new();
    }

    /// <summary>单个节点（实体）的快照。</summary>
    internal sealed class SnapshotEntity
    {
        /// <summary>节点 Guid。</summary>
        public Guid Guid { get; set; }

        /// <summary>用户 Id。</summary>
        public long Id { get; set; }

        /// <summary>节点名。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>启用状态。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>时间缩放。</summary>
        public float TimeScale { get; set; } = 1f;

        /// <summary>时间缩放模式枚举值。</summary>
        public byte TimeScaleMode { get; set; }

        /// <summary>更新顺序。</summary>
        public int UpdateOrder { get; set; }

        /// <summary>父节点 Guid；Guid.Empty 表示挂到场景根。</summary>
        public Guid ParentGuid { get; set; }

        /// <summary>节点类型全名（反射重建 Node 子类用）。</summary>
        public string NodeTypeFullName { get; set; } = string.Empty;

        /// <summary>同级顺序索引。</summary>
        public int SiblingIndex { get; set; }

        /// <summary>组件记录集合。</summary>
        public List<SnapshotComponent> Components { get; } = new();
    }

    /// <summary>单个组件的快照（负载已序列化为字节）。</summary>
    internal sealed class SnapshotComponent
    {
        /// <summary>类型键。</summary>
        public string TypeKey { get; set; } = string.Empty;

        /// <summary>
        /// 数值 TypeId（<b>采集阶段在主线程解析并冻结</b>）。
        /// <para>
        /// 预先解析的理由：写出在后台线程执行，而 <see cref="SaveRegistry"/> 是引擎对象，
        /// 后台不得访问；同时 TypeId 在采集完成时即固定，避免后台期间注册表变动导致不一致。
        /// </para>
        /// </summary>
        public ushort TypeId { get; set; }

        /// <summary>负载字节（由参与者 OnSave 序列化）。</summary>
        public byte[] Payload { get; set; } = Array.Empty<byte>();
    }

    /// <summary>一个 Tilemap 覆盖块的快照。</summary>
    internal sealed class SnapshotChunk
    {
        /// <summary>图层索引。</summary>
        public int LayerIndex { get; set; }

        /// <summary>块列坐标。</summary>
        public int ChunkX { get; set; }

        /// <summary>块行坐标。</summary>
        public int ChunkY { get; set; }

        /// <summary>块宽（格）。</summary>
        public ushort Width { get; set; }

        /// <summary>块高（格）。</summary>
        public ushort Height { get; set; }

        /// <summary>GID 数据（行优先）；null 表示"空覆盖"。</summary>
        public ushort[]? Gids { get; set; }
    }
}
