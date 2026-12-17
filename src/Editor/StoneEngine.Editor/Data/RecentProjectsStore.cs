using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 最近打开工程的记录项（用于编辑器启动主页的“最近的项目”列表）。
    /// </summary>
    public sealed class RecentProjectEntry
    {
        /// <summary>工程文件（.smgproj）绝对路径。</summary>
        public string FilePath { get; set; } = string.Empty;

        /// <summary>工程显示名（优先取工程内 Name）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>最近一次打开/创建的时间（UTC）。</summary>
        public DateTime LastOpenedUtc { get; set; }
    }

    /// <summary>
    /// 最近工程列表的本地持久化：写到用户本机 <c>LocalAppData/StoneEngine/recent-projects.json</c>。
    /// <para>
    /// 读写失败（目录不可写、JSON 损坏）一律降级为空列表/静默跳过，绝不阻塞编辑器启动或打开工程。
    /// </para>
    /// </summary>
    public static class RecentProjectsStore
    {
        /// <summary>列表最多保留的条数（新的在前）。</summary>
        public const int MaxEntries = 12;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
        };

        /// <summary>最近工程列表文件路径（每用户一份）。</summary>
        public static string StorePath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "StoneEngine",
            "recent-projects.json");

        /// <summary>读取最近工程列表（过滤无效项、去重、按最近打开时间倒序、限制条数）。</summary>
        public static List<RecentProjectEntry> Load()
        {
            try
            {
                if (!File.Exists(StorePath)) return new List<RecentProjectEntry>();
                var entries = JsonSerializer.Deserialize<List<RecentProjectEntry>>(
                    File.ReadAllText(StorePath), JsonOptions) ?? new List<RecentProjectEntry>();
                return entries
                    .Where(e => e != null && !string.IsNullOrWhiteSpace(e.FilePath))
                    .GroupBy(e => NormalizePath(e.FilePath), StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .OrderByDescending(e => e.LastOpenedUtc)
                    .Take(MaxEntries)
                    .ToList();
            }
            catch
            {
                // 配置文件损坏/不可读：返回空列表，不影响启动。
                return new List<RecentProjectEntry>();
            }
        }

        /// <summary>把一个工程提升到最近列表首位（已存在则去重并更新时间）。</summary>
        public static void AddOrPromote(string projectFilePath, string? displayName = null)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(projectFilePath)) return;
                string fullPath = NormalizePath(projectFilePath);
                List<RecentProjectEntry> entries = Load();
                entries.RemoveAll(e => string.Equals(NormalizePath(e.FilePath), fullPath, StringComparison.OrdinalIgnoreCase));
                entries.Insert(0, new RecentProjectEntry
                {
                    FilePath = fullPath,
                    Name = string.IsNullOrWhiteSpace(displayName)
                        ? Path.GetFileNameWithoutExtension(fullPath)
                        : displayName!.Trim(),
                    LastOpenedUtc = DateTime.UtcNow,
                });
                Save(entries.Take(MaxEntries).ToList());
            }
            catch
            {
                // 持久化失败不影响打开工程。
            }
        }

        /// <summary>从最近列表移除指定工程。</summary>
        public static void Remove(string projectFilePath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(projectFilePath)) return;
                string fullPath = NormalizePath(projectFilePath);
                List<RecentProjectEntry> entries = Load();
                if (entries.RemoveAll(e => string.Equals(NormalizePath(e.FilePath), fullPath, StringComparison.OrdinalIgnoreCase)) > 0)
                {
                    Save(entries);
                }
            }
            catch
            {
                // 忽略。
            }
        }

        /// <summary>清空最近列表。</summary>
        public static void Clear()
        {
            try
            {
                if (File.Exists(StorePath)) File.Delete(StorePath);
            }
            catch
            {
                // 忽略。
            }
        }

        private static void Save(List<RecentProjectEntry> entries)
        {
            string? dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tempPath = StorePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(entries, JsonOptions));
            File.Move(tempPath, StorePath, overwrite: true);
        }

        private static string NormalizePath(string path)
        {
            try { return Path.GetFullPath(path); }
            catch { return path; }
        }
    }
}
