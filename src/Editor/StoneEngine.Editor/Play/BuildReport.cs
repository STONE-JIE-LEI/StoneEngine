using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Editor.Play
{
    /// <summary>一次构建的可读报告（控制台/设置面板/测试共用）。</summary>
    public sealed class BuildReport
    {
        public List<string> Errors { get; init; } = new();
        public List<string> Warnings { get; init; } = new();
        public int SceneCount { get; init; }
        public int AssetCount { get; init; }
        public int AssetReferenceCount { get; init; }
        public int UnreferencedAssetCount { get; init; }
        public int ScriptCount { get; init; }
        public int OutputFileCount { get; init; }
        public long OutputBytes { get; init; }
        public double ElapsedMs { get; init; }

        public string Summary()
        {
            string state = Errors.Count == 0 ? "PASS" : "FAIL";
            return $"BUILD_{state} scenes={SceneCount} assets={AssetCount} " +
                   $"refs={AssetReferenceCount} unused={UnreferencedAssetCount} " +
                   $"scripts={ScriptCount} files={OutputFileCount} " +
                   $"size={OutputBytes / 1024.0:0.0}KB time={ElapsedMs:0}ms";
        }

        /// <summary>把警告压成最多 <paramref name="max"/> 行，避免控制台刷屏。</summary>
        public IEnumerable<string> WarningPreview(int max = 8)
            => Warnings.Take(System.Math.Max(0, max));
    }
}
