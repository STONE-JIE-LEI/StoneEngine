using System.Text;

namespace StoneEngine.SpineImport;

/// <summary>转换报告中的问题级别。Info/Warning 不影响成功；Skipped 表示 --best-effort 下已跳过的不支持项；Error 使转换失败。</summary>
public enum ImportIssueLevel
{
    Info = 0,
    Warning = 1,
    Skipped = 2,
    Error = 3,
}

/// <summary>一条转换诊断：code + 输入 JSON/atlas 路径 + 人类可读说明。</summary>
public sealed record ImportIssue(ImportIssueLevel Level, string Code, string Path, string Message);

/// <summary>导入 / 图集转换共用的诊断与计数载体。</summary>
public sealed class ImportReport
{
    private readonly List<ImportIssue> _issues = new();

    /// <summary>按发生顺序的全部诊断。</summary>
    public IReadOnlyList<ImportIssue> Issues => _issues;

    /// <summary>结构/转换计数（键名稳定：bones、slots、skins、regionAttachments、meshAttachments…）。</summary>
    public Dictionary<string, int> Counts { get; } = new(StringComparer.Ordinal);

    public int ErrorCount => _issues.Count(i => i.Level == ImportIssueLevel.Error);
    public int SkippedCount => _issues.Count(i => i.Level == ImportIssueLevel.Skipped);
    public int WarningCount => _issues.Count(i => i.Level == ImportIssueLevel.Warning);
    public bool HasErrors => ErrorCount > 0;

    public void Add(ImportIssueLevel level, string code, string path, string message)
        => _issues.Add(new ImportIssue(level, code, path, message));

    public void Info(string code, string path, string message) => Add(ImportIssueLevel.Info, code, path, message);
    public void Warning(string code, string path, string message) => Add(ImportIssueLevel.Warning, code, path, message);
    public void Error(string code, string path, string message) => Add(ImportIssueLevel.Error, code, path, message);
    public void Skipped(string code, string path, string message) => Add(ImportIssueLevel.Skipped, code, path, message);

    /// <summary>计数 +n（缺省 1）。</summary>
    public void Count(string key, int n = 1)
    {
        Counts.TryGetValue(key, out int current);
        Counts[key] = current + n;
    }

    /// <summary>把另一份报告并入本报告（用于 skeleton + atlas 合并）。</summary>
    public void Merge(ImportReport other)
    {
        if (other == null) return;
        _issues.AddRange(other.Issues);
        foreach (var kv in other.Counts)
        {
            Counts.TryGetValue(kv.Key, out int current);
            Counts[kv.Key] = current + kv.Value;
        }
    }

    /// <summary>渲染为文本报告：状态、输出、计数与诊断清单。不写时间戳，便于做稳定快照。</summary>
    public string ToText(string title, string source, params string[] outputs)
    {
        var sb = new StringBuilder();
        sb.AppendLine(title);
        sb.AppendLine("source: " + source);
        if (outputs.Length > 0)
        {
            for (int i = 0; i < outputs.Length; i++)
            {
                if (!string.IsNullOrEmpty(outputs[i])) sb.AppendLine((i == 0 ? "output: " : "outputAtlas: ") + outputs[i]);
            }
        }
        sb.AppendLine("status: " + (HasErrors ? "FAIL" : "PASS"));
        sb.Append("counts:");
        foreach (var kv in Counts.OrderBy(k => k.Key, StringComparer.Ordinal))
            sb.Append(" " + kv.Key + "=" + kv.Value);
        sb.AppendLine();
        sb.AppendLine("issues: " + _issues.Count + " (error=" + ErrorCount + ", skipped=" + SkippedCount + ", warning=" + WarningCount + ")");
        foreach (ImportIssue issue in _issues)
        {
            string level = issue.Level switch
            {
                ImportIssueLevel.Info => "INFO",
                ImportIssueLevel.Warning => "WARN",
                ImportIssueLevel.Skipped => "SKIPPED",
                _ => "ERROR",
            };
            sb.AppendLine("  [" + level + "] " + issue.Code + " @" + issue.Path + " — " + issue.Message);
        }
        return sb.ToString();
    }
}
