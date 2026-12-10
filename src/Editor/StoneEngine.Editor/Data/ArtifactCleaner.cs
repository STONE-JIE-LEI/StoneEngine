using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StoneEngine.Editor.Data;

/// <summary>
/// <b>自检 / 构建临时产物清理</b>：把 <c>%TEMP%/StoneEngineSelfCheck</c> 下的旧自检工程、
/// 以及历史遗留在 bin 下的 <c>selfcheck-*</c> 目录按"最后写入时间"清掉。
/// <para>
/// 安全策略：<b>默认只扫描报告</b>（dry-run），只有显式 apply 才删除；只碰这两个白名单目录，
/// 不递归项目源目录、不碰回收站、不碰用户的 Builds 输出。
/// </para>
/// </summary>
public static class ArtifactCleaner
{
    /// <summary>一条可清理项。</summary>
    public sealed record Entry(string Path, bool IsDirectory, long Bytes, DateTime LastWriteUtc, string Category);

    /// <summary>默认自检临时根（与 <c>CreateSelfCheckRoot</c> 同源）。</summary>
    public static string DefaultTempRoot => Path.Combine(Path.GetTempPath(), "StoneEngineSelfCheck");

    /// <summary>
    /// 列出可清理项。
    /// </summary>
    /// <param name="olderThanDays">只清理"最后写入早于 N 天"的项（0 = 全部）。</param>
    /// <param name="tempRootOverride">自检临时根（自检用；null = <see cref="DefaultTempRoot"/>）。</param>
    /// <param name="legacyRootOverride">历史 bin 所在目录（null = 编辑器可执行文件目录）。</param>
    public static IReadOnlyList<Entry> Plan(int olderThanDays = 1, string? tempRootOverride = null,
        string? legacyRootOverride = null)
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-Math.Max(0, olderThanDays));
        var entries = new List<Entry>();

        string tempRoot = tempRootOverride ?? DefaultTempRoot;
        if (Directory.Exists(tempRoot))
        {
            foreach (string dir in Directory.EnumerateDirectories(tempRoot))
                TryAddDirectory(dir, "自检临时工程", cutoff, entries);
            foreach (string file in Directory.EnumerateFiles(tempRoot))
                TryAddFile(file, "自检临时文件", cutoff, entries);
        }

        string legacyRoot = legacyRootOverride ?? AppContext.BaseDirectory;
        if (Directory.Exists(legacyRoot))
        {
            foreach (string dir in Directory.EnumerateDirectories(legacyRoot, "selfcheck-*"))
                TryAddDirectory(dir, "旧自检目录（bin 内）", cutoff, entries);
        }

        return entries.OrderByDescending(e => e.Bytes).ToList();
    }

    private static void TryAddDirectory(string path, string category, DateTime cutoff, List<Entry> sink)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (info.LastWriteTimeUtc > cutoff) return;
            long bytes = 0;
            foreach (FileInfo file in info.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { bytes += file.Length; } catch { }
            }
            sink.Add(new Entry(path, true, bytes, info.LastWriteTimeUtc, category));
        }
        catch { }
    }

    private static void TryAddFile(string path, string category, DateTime cutoff, List<Entry> sink)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.LastWriteTimeUtc > cutoff) return;
            sink.Add(new Entry(path, false, info.Length, info.LastWriteTimeUtc, category));
        }
        catch { }
    }

    /// <summary>执行清理（调用方必须已获得用户确认）。</summary>
    /// <returns>释放的字节数。</returns>
    public static long Apply(IEnumerable<Entry> entries, out int deleted, out int failed)
    {
        long freed = 0;
        deleted = 0;
        failed = 0;
        foreach (Entry entry in entries)
        {
            try
            {
                if (entry.IsDirectory) Directory.Delete(entry.Path, recursive: true);
                else File.Delete(entry.Path);
                freed += entry.Bytes;
                deleted++;
            }
            catch { failed++; }
        }
        return freed;
    }

    /// <summary>人类可读的字节格式。</summary>
    public static string FormatBytes(long bytes)
        => bytes >= 1024L * 1024 * 1024 ? $"{bytes / 1024d / 1024 / 1024:0.0} GB"
            : bytes >= 1024 * 1024 ? $"{bytes / 1024d / 1024:0.0} MB"
            : $"{bytes / 1024d:0.0} KB";
}
