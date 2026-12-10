using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StoneEngine.Save.Slots
{
    /// <summary>
    /// 槽位管理器：负责槽位目录布局、元数据 JSON 读写与槽位枚举/删除。
    /// <para>目录布局：<c>&lt;SaveRoot&gt;/Slot{n}/</c>（<c>-1</c> 为快速存档槽）。</para>
    /// </summary>
    internal static class SaveSlotManager
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        /// <summary>获取槽位目录名（-1 → quicksave）。</summary>
        public static string GetSlotFolderName(int slotIndex)
            => slotIndex < 0 ? "quicksave" : $"Slot{slotIndex}";

        /// <summary>获取槽位目录绝对路径。</summary>
        public static string GetSlotDirectory(string saveRoot, int slotIndex)
            => Path.Combine(saveRoot, GetSlotFolderName(slotIndex));

        /// <summary>枚举全部已存在槽位。槽位号从目录名解析。</summary>
        public static IReadOnlyList<SaveSlotInfo> Enumerate(string saveRoot)
        {
            var list = new List<SaveSlotInfo>();
            if (!Directory.Exists(saveRoot)) return list;

            foreach (string dir in Directory.GetDirectories(saveRoot))
            {
                string name = Path.GetFileName(dir);
                int slotIndex;
                if (string.Equals(name, "quicksave", StringComparison.OrdinalIgnoreCase)) slotIndex = -1;
                else if (name.StartsWith("Slot", StringComparison.OrdinalIgnoreCase)
                         && int.TryParse(name.AsSpan(4), out int parsed)) slotIndex = parsed;
                else continue;

                string savePath = Path.Combine(dir, SaveFormat.SaveFileName);
                if (!File.Exists(savePath)) continue;

                string metaPath = Path.Combine(dir, SaveFormat.MetadataFileName);
                SaveMetadata? meta = null;
                if (File.Exists(metaPath))
                {
                    try { meta = ReadMetadata(metaPath); }
                    catch (Exception ex) { Debug.WriteLine($"[Save] 元数据读取失败 {metaPath}：{ex.Message}"); }
                }

                string thumbPath = Path.Combine(dir, SaveFormat.ThumbnailFileName);
                list.Add(new SaveSlotInfo
                {
                    SlotIndex = slotIndex,
                    DirectoryPath = dir,
                    SaveFilePath = savePath,
                    ThumbnailPath = File.Exists(thumbPath) ? thumbPath : null,
                    Metadata = meta,
                    LastWriteUtc = File.GetLastWriteTimeUtc(savePath)
                });
            }

            list.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
            return list;
        }

        /// <summary>获取单个槽位信息。</summary>
        public static SaveSlotInfo? Get(string saveRoot, int slotIndex)
        {
            string dir = GetSlotDirectory(saveRoot, slotIndex);
            string savePath = Path.Combine(dir, SaveFormat.SaveFileName);
            if (!File.Exists(savePath)) return null;

            string metaPath = Path.Combine(dir, SaveFormat.MetadataFileName);
            SaveMetadata? meta = null;
            if (File.Exists(metaPath))
            {
                try { meta = ReadMetadata(metaPath); } catch { /* 忽略 */ }
            }

            string thumbPath = Path.Combine(dir, SaveFormat.ThumbnailFileName);
            return new SaveSlotInfo
            {
                SlotIndex = slotIndex,
                DirectoryPath = dir,
                SaveFilePath = savePath,
                ThumbnailPath = File.Exists(thumbPath) ? thumbPath : null,
                Metadata = meta,
                LastWriteUtc = File.GetLastWriteTimeUtc(savePath)
            };
        }

        /// <summary>删除槽位目录。</summary>
        public static void Delete(string saveRoot, int slotIndex)
        {
            string dir = GetSlotDirectory(saveRoot, slotIndex);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        /// <summary>把元数据序列化为 JSON 字符串。</summary>
        public static string SerializeMetadata(SaveMetadata metadata)
        {
            var dto = MetadataDto.From(metadata);
            return JsonSerializer.Serialize(dto, JsonOptions);
        }

        /// <summary>写出 slot.meta.json。</summary>
        public static void WriteMetadata(string slotDir, SaveMetadata metadata)
        {
            Directory.CreateDirectory(slotDir);
            string json = SerializeMetadata(metadata);
            File.WriteAllText(Path.Combine(slotDir, SaveFormat.MetadataFileName), json);
        }

        /// <summary>读取 slot.meta.json。</summary>
        public static SaveMetadata ReadMetadata(string metaPath)
        {
            string json = File.ReadAllText(metaPath);
            var dto = JsonSerializer.Deserialize<MetadataDto>(json, JsonOptions) ?? new MetadataDto();
            return dto.ToMetadata();
        }

        /// <summary>元数据 JSON 传输对象（显式字段，隔离引擎内部结构与磁盘格式）。</summary>
        internal sealed class MetadataDto
        {
            public int FormatVersion { get; set; } = SaveFormat.Version;
            public string CreatedUtc { get; set; } = DateTime.UtcNow.ToString("O");
            public double PlayTimeSeconds { get; set; }
            public string SceneName { get; set; } = string.Empty;
            public string PlayerName { get; set; } = string.Empty;
            public float PlayerX { get; set; }
            public float PlayerY { get; set; }
            public string? ThumbnailFile { get; set; }
            public int SaveVersion { get; set; }
            public string? GameVersion { get; set; }
            public long WorldSeed { get; set; }
            public Dictionary<string, object?>? Custom { get; set; }

            public static MetadataDto From(SaveMetadata m) => new()
            {
                CreatedUtc = m.CreatedUtc.ToString("O"),
                PlayTimeSeconds = m.PlayTime.TotalSeconds,
                SceneName = m.SceneName,
                PlayerName = m.PlayerName,
                PlayerX = m.PlayerPosition.X,
                PlayerY = m.PlayerPosition.Y,
                ThumbnailFile = m.ThumbnailFile,
                SaveVersion = m.SaveVersion,
                GameVersion = m.GameVersion,
                WorldSeed = m.WorldSeed,
                // 空字典不落盘（保持 JSON 干净）；反序列化时重建为空字典
                Custom = m.Custom.Count > 0 ? new Dictionary<string, object?>(m.Custom) : null
            };

            public SaveMetadata ToMetadata() => new()
            {
                CreatedUtc = DateTime.TryParse(CreatedUtc, out var dt) ? dt.ToUniversalTime() : DateTime.UtcNow,
                PlayTime = TimeSpan.FromSeconds(PlayTimeSeconds),
                SceneName = SceneName,
                PlayerName = PlayerName,
                PlayerPosition = new Vector2(PlayerX, PlayerY),
                ThumbnailFile = ThumbnailFile,
                SaveVersion = SaveVersion,
                GameVersion = GameVersion,
                WorldSeed = WorldSeed,
                Custom = Custom != null
                    ? new Dictionary<string, object?>(NormalizeCustom(Custom))
                    : new Dictionary<string, object?>()
            };

            /// <summary>
            /// 把 <see cref="Custom"/> 从 JSON 树（<see cref="JsonElement"/>）还原为
            /// 字符串 / 数值 / 布尔 / null / 列表 / 字典 等普通 CLR 对象。
            /// <para>
            /// 不做这层归一化的话，游戏拿到的会是 <see cref="JsonElement"/>，
            /// 每次取值都得自己判类型 —— 自定义字段的意义就在于"游戏直接读写"。
            /// </para>
            /// </summary>
            private static Dictionary<string, object?> NormalizeCustom(Dictionary<string, object?> raw)
            {
                var result = new Dictionary<string, object?>(raw.Count);
                foreach (var kv in raw) result[kv.Key] = Normalize(kv.Value);
                return result;
            }

            private static object? Normalize(object? value)
            {
                if (value is not JsonElement e) return value;
                switch (e.ValueKind)
                {
                    case JsonValueKind.String: return e.GetString();
                    // 注意：整数必须保留整型。写成 `l : e.GetDouble()` 会被推断成 double，
                    // 整数字段往返后变成 0.0 这类浮点值，游戏侧比较会莫名其妙失败。
                    case JsonValueKind.Number: return e.TryGetInt64(out long l) ? l : (object)e.GetDouble();
                    case JsonValueKind.True: return true;
                    case JsonValueKind.False: return false;
                    case JsonValueKind.Null:
                    case JsonValueKind.Undefined: return null;
                    case JsonValueKind.Array:
                        var list = new List<object?>();
                        foreach (var item in e.EnumerateArray()) list.Add(Normalize(item));
                        return list;
                    case JsonValueKind.Object:
                        var dict = new Dictionary<string, object?>();
                        foreach (var p in e.EnumerateObject()) dict[p.Name] = Normalize(p.Value);
                        return dict;
                    default: return e.ToString();
                }
            }
        }
    }
}
