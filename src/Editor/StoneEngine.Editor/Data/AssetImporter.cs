using System;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 资源导入最小管线（P5）：把外部图片/JSON 拷入工程 Content 目录，并枚举已导入资产。
    /// 编辑器内资产即工程 Content 下的松散文件；运行时经 IResourceManager.Register 挂载。
    /// </summary>
    public static class AssetImporter
    {
        /// <summary>支持的导入扩展名（小写）。纹理/音频/TileMap/JSON/字体均可导入落盘。</summary>
        // ★ 与 AssetCatalog 分类、assets.json 类型同源（单一注册表）；新增资产类型只改 AssetKindRegistry。
        public static readonly string[] SupportedExtensions = AssetKindRegistry.SupportedExtensions.ToArray();
        /// <summary>导入单个文件到 Content（覆盖同名），返回相对 Content 的路径；失败返回 null。</summary>
        public static string? Import(EditorProject project, string sourceFile, string? subDir = null)
        {
            if (string.IsNullOrEmpty(project.RootPath) || !File.Exists(sourceFile)) return null;
            string ext = Path.GetExtension(sourceFile).ToLowerInvariant();
            if (Array.IndexOf(SupportedExtensions, ext) < 0) return null;

            string targetDir = subDir == null ? project.ContentDir : Path.Combine(project.ContentDir, subDir);
            Directory.CreateDirectory(targetDir);
            string dest = Path.Combine(targetDir, Path.GetFileName(sourceFile));
            File.Copy(sourceFile, dest, overwrite: true);
            return subDir == null ? Path.GetFileName(sourceFile) : $"{subDir}/{Path.GetFileName(sourceFile)}";
        }

        /// <summary>枚举 Content 下全部支持类型的资源（相对路径，/ 分隔）。</summary>
        public static IReadOnlyList<string> ListAssets(EditorProject project)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(project.RootPath) || !Directory.Exists(project.ContentDir))
                return list;
            var roots = new Stack<string>();
            roots.Push(project.ContentDir);
            while (roots.Count > 0)
            {
                string dir = roots.Pop();
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (Array.IndexOf(SupportedExtensions, ext) >= 0)
                        list.Add(Path.GetRelativePath(project.ContentDir, file).Replace('\\', '/'));
                }
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    roots.Push(sub);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }
    }
}