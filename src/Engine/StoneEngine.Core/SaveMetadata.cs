using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 一次存档的游戏元数据（供读档界面展示）。落盘时序列化为 <c>slot.meta.json</c>。
    /// 由游戏在调用 <see cref="ISaveSystem.Save"/> 时提供；未提供字段由系统填默认值。
    /// </summary>
    public sealed class SaveMetadata
    {
        /// <summary>创建时间（UTC）。</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>累计游玩时长。</summary>
        public TimeSpan PlayTime { get; set; }

        /// <summary>存档时所在场景名。</summary>
        public string SceneName { get; set; } = string.Empty;

        /// <summary>玩家名 / 存档名（界面展示用）。</summary>
        public string PlayerName { get; set; } = string.Empty;

        /// <summary>玩家世界坐标（界面展示用）。</summary>
        public Vector2 PlayerPosition { get; set; }

        /// <summary>缩略图文件名（相对槽位目录；通常为 "thumbnail.png"）。</summary>
        public string? ThumbnailFile { get; set; }

        /// <summary>存档格式版本（由系统写入）。</summary>
        public int SaveVersion { get; set; }

        /// <summary>游戏版本字符串。</summary>
        public string? GameVersion { get; set; }

        /// <summary>
        /// 世界种子（游戏自定义）。纯展示/校验用 —— 引擎不解释其含义，只负责往返。
        /// </summary>
        public long WorldSeed { get; set; }

        /// <summary>
        /// 游戏自定义字段（严格往返，供游戏放自己的数据）。
        /// <para>键区分大小写；值必须是 JSON 可直接序列化的类型（string / 数值 / bool / null / 数组 / 字典）。</para>
        /// </summary>
        public System.Collections.Generic.Dictionary<string, object?> Custom { get; set; }
            = new();
    }

    /// <summary>
    /// 槽位信息（枚举结果）。聚合元数据与文件路径，供读档 UI 直接消费。
    /// </summary>
    public sealed class SaveSlotInfo
    {
        /// <summary>槽位号（-1 表示快速存档槽）。</summary>
        public int SlotIndex { get; init; }

        /// <summary>槽位目录绝对路径。</summary>
        public string DirectoryPath { get; init; } = string.Empty;

        /// <summary>主存档文件绝对路径。</summary>
        public string SaveFilePath { get; init; } = string.Empty;

        /// <summary>缩略图绝对路径（可能为 null）。</summary>
        public string? ThumbnailPath { get; init; }

        /// <summary>元数据（可能为 null：文件损坏或非本系统写入）。</summary>
        public SaveMetadata? Metadata { get; init; }

        /// <summary>文件最后写入时间（回退展示用）。</summary>
        public DateTime LastWriteUtc { get; init; }
    }

    /// <summary>保存作业状态快照（供 UI 显示进度与错误）。</summary>
    public sealed class SaveJobStatus
    {
        /// <summary>当前状态名（与 <c>SaveJobState</c> 对应）。</summary>
        public string State { get; init; } = "Idle";

        /// <summary>进度 0..1。</summary>
        public float Progress { get; init; }

        /// <summary>正在操作的槽位号（未在作业中为 -1）。</summary>
        public int SlotIndex { get; init; } = -1;

        /// <summary>错误信息（仅 Faulted 状态非空）。</summary>
        public string? ErrorMessage { get; init; }
    }

    /// <summary>保存成功事件参数。</summary>
    public sealed class SaveCompletedEventArgs : EventArgs
    {
        /// <summary>完成的槽位号。</summary>
        public int SlotIndex { get; init; }

        /// <summary>本次保存的元数据。</summary>
        public SaveMetadata? Metadata { get; init; }
    }

    /// <summary>保存失败事件参数。</summary>
    public sealed class SaveFailedEventArgs : EventArgs
    {
        /// <summary>槽位号。</summary>
        public int SlotIndex { get; init; }

        /// <summary>失败原因。</summary>
        public Exception Exception { get; init; } = null!;
    }
}
