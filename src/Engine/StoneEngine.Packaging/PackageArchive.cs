using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StoneEngine.Packaging
{
    /// <summary>包种类。</summary>
    public enum PackageKind
    {
        /// <summary>引擎运行库包（.sepkg）：PlayerHost + 引擎依赖。</summary>
        Engine,
        /// <summary>游戏数据包（.segpkg）：game.json + Content/Scenes/Scripts。</summary>
        Game,
    }

    /// <summary>包根目录的 <c>package.json</c> 元数据。</summary>
    public sealed class PackageManifest
    {
        /// <summary>格式版本（当前 1）。</summary>
        public int FormatVersion { get; set; } = 1;
        /// <summary>包种类："engine" / "game"。</summary>
        public string Kind { get; set; } = "game";
        /// <summary>包名（工程名 / 引擎名）。</summary>
        public string Name { get; set; } = "Game";
        /// <summary>包版本（工程版本 / 引擎版本）。</summary>
        public string Version { get; set; } = "1.0.0";
        /// <summary>入口文件（engine = Player exe；game = game.json）。</summary>
        public string Entry { get; set; } = "game.json";
        /// <summary>创建时间（UTC）。</summary>
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        /// <summary>文件数（不含 package.json）。</summary>
        public int FileCount { get; set; }
        /// <summary>解压后总字节数。</summary>
        public long TotalBytes { get; set; }

        /// <summary>解析种类。</summary>
        public PackageKind KindValue =>
            string.Equals(Kind, "engine", StringComparison.OrdinalIgnoreCase)
                ? PackageKind.Engine : PackageKind.Game;
    }

    /// <summary>包读写与安全解压。</summary>
    public static class PackageArchive
    {
        /// <summary>引擎包扩展名。</summary>
        public const string EngineExtension = ".sepkg";
        /// <summary>游戏包扩展名。</summary>
        public const string GameExtension = ".segpkg";
        /// <summary>包元数据文件名。</summary>
        public const string ManifestFileName = "package.json";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
        };

        /// <summary>把目录打成包；目录内文件位于包根，另写入 package.json。</summary>
        public static PackageManifest Create(string sourceDirectory, string outputPath,
            PackageKind kind, string name, string version, string entry,
            CancellationToken cancellationToken = default)
        {
            if (!Directory.Exists(sourceDirectory))
                throw new DirectoryNotFoundException($"包源目录不存在：{sourceDirectory}");
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("输出包路径为空", nameof(outputPath));

            string fullSource = Path.GetFullPath(sourceDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var manifest = new PackageManifest
            {
                Kind = kind == PackageKind.Engine ? "engine" : "game",
                Name = string.IsNullOrWhiteSpace(name) ? "Game" : name.Trim(),
                Version = string.IsNullOrWhiteSpace(version) ? "1.0.0" : version.Trim(),
                Entry = entry,
                CreatedUtc = DateTime.UtcNow,
            };

            var files = Directory.EnumerateFiles(fullSource, "*", SearchOption.AllDirectories)
                .Select(f => (Full: f, Rel: Path.GetRelativePath(fullSource, f).Replace('\\', '/')))
                .OrderBy(f => f.Rel, StringComparer.OrdinalIgnoreCase)
                .ToList();
            manifest.FileCount = files.Count;
            manifest.TotalBytes = files.Sum(f => new FileInfo(f.Full).Length);

            string? dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(outputPath)) File.Delete(outputPath);

            using var archive = ZipFile.Open(outputPath, ZipArchiveMode.Create);
            var manifestEntry = archive.CreateEntry(ManifestFileName, CompressionLevel.Optimal);
            using (var stream = manifestEntry.Open())
                JsonSerializer.Serialize(stream, manifest, JsonOptions);

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.Equals(file.Rel, ManifestFileName, StringComparison.OrdinalIgnoreCase))
                    continue; // 已用新元数据覆盖（源目录若残留旧 package.json）
                archive.CreateEntryFromFile(file.Full, file.Rel, CompressionLevel.Optimal);
            }
            return manifest;
        }

        /// <summary>读取包元数据（不落盘）。</summary>
        public static PackageManifest ReadManifest(string packagePath)
        {
            using var archive = ZipFile.OpenRead(packagePath);
            ZipArchiveEntry? entry = archive.GetEntry(ManifestFileName);
            if (entry == null) throw new InvalidDataException($"包缺少 {ManifestFileName}：{packagePath}");
            using var stream = entry.Open();
            PackageManifest? manifest = JsonSerializer.Deserialize<PackageManifest>(stream, JsonOptions);
            if (manifest == null) throw new InvalidDataException($"包元数据解析失败：{packagePath}");
            if (manifest.FormatVersion > 1)
                throw new InvalidDataException(
                    $"包格式版本 {manifest.FormatVersion} 高于当前支持 1：{packagePath}");
            return manifest;
        }

        /// <summary>校验包并返回元数据；扩展名/种类不匹配时抛异常。</summary>
        public static PackageManifest Verify(string packagePath, PackageKind expected)
        {
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("包不存在", packagePath);
            PackageManifest manifest = ReadManifest(packagePath);
            if (manifest.KindValue != expected)
                throw new InvalidDataException(
                    $"包种类不匹配：期望 {expected}，实际 {manifest.KindValue}（{packagePath}）");
            string ext = Path.GetExtension(packagePath);
            string want = expected == PackageKind.Engine ? EngineExtension : GameExtension;
            if (!string.Equals(ext, want, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"包扩展名应为 {want}：{packagePath}");
            return manifest;
        }

        /// <summary>
        /// 安全解压到空目录：拒绝绝对路径/`..`/符号链接，防止 zip-slip。
        /// 调用方负责目标目录生命周期（launcher 用临时目录 + 原子换名）。
        /// </summary>
        public static void Extract(string packagePath, string destination,
            PackageManifest? expectedManifest = null, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("包不存在", packagePath);
            string root = Path.GetFullPath(destination)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(root);

            using var archive = ZipFile.OpenRead(packagePath);
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith("/", StringComparison.Ordinal))
                    continue; // 目录项
                string rel = entry.FullName.Replace('\\', '/');
                if (rel.StartsWith("/", StringComparison.Ordinal) || rel.Contains(':'))
                    throw new InvalidDataException($"包内非法绝对路径：{entry.FullName}");
                string target = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(target, root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"包内路径越界：{entry.FullName}");
                string? dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                entry.ExtractToFile(target, overwrite: true);
            }

            if (expectedManifest != null && string.IsNullOrWhiteSpace(expectedManifest.Entry))
                throw new InvalidDataException("包元数据缺少 entry");
            if (expectedManifest != null)
            {
                string entryPath = Path.Combine(root,
                    expectedManifest.Entry.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(entryPath))
                    throw new InvalidDataException(
                        $"包入口不存在：{expectedManifest.Entry}（{packagePath}）");
            }
        }

        /// <summary>计算包文件 SHA256（缓存键）。</summary>
        public static string ComputeHash(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
    }
}
