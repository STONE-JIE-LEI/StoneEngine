using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Resources;

namespace StoneEngine.Editor.Play
{
    /// <summary>保守资源裁剪计划：只复制闭包内文件，并重写 assets.json。</summary>
    public sealed class AssetPrunePlan
    {
        public HashSet<string> RelativePaths { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<AssetManifestEntry> Entries { get; } = new();
        public List<string> Warnings { get; } = new();
    }

    /// <summary>
    /// 从场景资产引用出发计算保守依赖闭包。
    /// <para>
    /// 规则：直接引用的资产 + assets.json；动画/状态机/Tilemap/Sepa 会按“同目录”保守纳入，
    /// 文本资产会扫描其它已知资产名。脚本动态拼接的资源名无法静态识别，由 UI 提示用户实测。
    /// </para>
    /// </summary>
    public static class AssetDependencyGraph
    {
        public static AssetPrunePlan Build(
            IReadOnlyDictionary<string, AssetManifestEntry> assets,
            IEnumerable<AssetReference> references,
            string contentDirectory)
        {
            var plan = new AssetPrunePlan();
            var byName = assets;
            var included = new HashSet<string>(StringComparer.Ordinal);

            foreach (var reference in references)
                if (byName.ContainsKey(reference.AssetName))
                    included.Add(reference.AssetName);

            // assets.json 是运行时资源注册入口，必须保留。
            plan.RelativePaths.Add("assets.json");

            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (string name in included.ToArray())
                {
                    if (!byName.TryGetValue(name, out var entry)) continue;
                    string uri = Normalize(entry.uri);
                    if (string.IsNullOrWhiteSpace(uri) || uri.StartsWith("res:", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (plan.RelativePaths.Add(uri)) changed = true;

                    string ext = Path.GetExtension(uri).ToLowerInvariant();
                    // 动画/状态机/图集/瓦片地图通常有同目录子资源；保守纳入整个目录。
                    // 骨骼动画：.skel/.skelb 对应 .skatlas + 页面贴图，.skatlas 对应页面贴图，均在 Content 内；
                    // 同目录保守纳入可兜底「页面名/图集名未按资产名书写」或 .skel 超过文本扫描大小上限的情况。
                    if (ext is ".anim" or ".asm" or ".sepa" or ".setmx" or ".skel" or ".skelb" or ".skatlas")
                    {
                        string? dir = Path.GetDirectoryName(uri.Replace('/', Path.DirectorySeparatorChar));
                        if (!string.IsNullOrEmpty(dir))
                        {
                            string prefix = dir.Replace('\\', '/').TrimEnd('/') + "/";
                            foreach (var (otherName, other) in byName)
                            {
                                string otherUri = Normalize(other.uri);
                                if (otherUri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                    && included.Add(otherName))
                                    changed = true;
                            }
                        }
                    }

                    // 文本元数据中出现的已知资产名（atlas/anim/asm 的间接引用；.gui 引用字体/主题/贴图）。
                    // 骨骼动画：.skel 的 skeleton.atlas 引用 .skatlas；.skatlas 的页名引用页面贴图 —— 二者都是文本，按名闭包。
                    // （.skelb 是二进制，无法文本扫描，由上面的同目录保守纳入兜底。）
                    if (ext is ".anim" or ".asm" or ".sepa" or ".setmx" or ".json" or ".fx" or ".gui" or ".comc" or ".uith" or ".cvsh" or ".sntpl" or ".skel" or ".skatlas")
                    {
                        string full = Path.Combine(contentDirectory, uri.Replace('/', Path.DirectorySeparatorChar));
                        try
                        {
                            if (File.Exists(full) && new FileInfo(full).Length <= 4 * 1024 * 1024)
                            {
                                string text = File.ReadAllText(full);
                                foreach (string otherName in byName.Keys)
                                {
                                    if (!included.Contains(otherName) && TextReferencesAsset(text, otherName))
                                    {
                                        included.Add(otherName);
                                        changed = true;
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            plan.Warnings.Add($"[Prune] 依赖扫描失败：{uri}（{ex.GetType().Name}）");
                        }
                    }
                }
            }

            foreach (string name in included.OrderBy(n => n, StringComparer.Ordinal))
            {
                if (byName.TryGetValue(name, out var entry)) plan.Entries.Add(entry);
                else plan.Warnings.Add($"[Prune] 引用资产不在 assets.json：{name}");
            }
            return plan;
        }

        /// <summary>
        /// 文本是否引用某资产名。
        /// <para>★ legacy .gui.json 在 Catalog 里的名字是 <c>ui/A.gui</c>，而实例里存 canonical
        /// <c>ui/A</c>；只做原文 Contains 会漏掉资产。这里对 .gui/.comc 名字同时匹配去扩展名的形式。</para>
        /// </summary>
        private static bool TextReferencesAsset(string text, string assetName)
        {
            if (text.Contains(assetName, StringComparison.Ordinal)) return true;
            if (assetName.EndsWith(".gui", StringComparison.OrdinalIgnoreCase)
                && text.Contains(assetName[..^4], StringComparison.Ordinal)) return true;
            if (assetName.EndsWith(".comc", StringComparison.OrdinalIgnoreCase)
                && text.Contains(assetName[..^5], StringComparison.Ordinal)) return true;
            return false;
        }

        private static string Normalize(string? uri)
            => (uri ?? string.Empty).Replace('\\', '/').TrimStart('/');
    }
}
