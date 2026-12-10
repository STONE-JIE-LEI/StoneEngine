using System;
using System.Linq;

namespace StoneEngine.Editor.Data;

/// <summary><c>--clean-artifacts</c> 命令实现（不启动编辑器；供 CI/日常清理）。</summary>
public static class ArtifactCleanerCli
{
    /// <summary>执行清理命令。</summary>
    /// <param name="apply">true = 真正删除；false = 只报告。</param>
    /// <param name="olderThanDays">只处理早于 N 天的项。</param>
    /// <returns>进程退出码（0 成功；1 有删除失败）。</returns>
    public static int Run(bool apply, int olderThanDays)
    {
        var entries = ArtifactCleaner.Plan(olderThanDays);
        long total = entries.Sum(e => e.Bytes);
        Console.WriteLine($"[清理] 临时根：{ArtifactCleaner.DefaultTempRoot}");
        Console.WriteLine($"[清理] 阈值：{olderThanDays} 天 · 候选 {entries.Count} 项 · 共 {ArtifactCleaner.FormatBytes(total)}");
        foreach (var entry in entries.Take(30))
            Console.WriteLine($"  · [{entry.Category}] {entry.Path}（{ArtifactCleaner.FormatBytes(entry.Bytes)}）");
        if (entries.Count > 30) Console.WriteLine($"  · …另有 {entries.Count - 30} 项");

        if (!apply)
        {
            Console.WriteLine("CLEAN_DRYRUN（未删除任何文件；加 --clean-apply 执行）");
            return 0;
        }

        long freed = ArtifactCleaner.Apply(entries, out int deleted, out int failed);
        Console.WriteLine($"[清理] 已删除 {deleted} 项，释放 {ArtifactCleaner.FormatBytes(freed)}；失败 {failed} 项");
        Console.WriteLine(failed == 0 ? "CLEAN_APPLY_PASS" : "CLEAN_APPLY_FAILED");
        return failed == 0 ? 0 : 1;
    }
}
