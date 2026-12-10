using System;
using System.IO;
using System.Linq;

namespace StoneEngine.Editor.Play
{
    /// <summary>
    /// Play 输出路径计算（纯函数 + 少量目录探测）：
    /// <c>&lt;工程根&gt;/Builds/&lt;Debug|Release&gt;/&lt;项目名&gt;/</c>。
    /// 构建产物不再写进编辑器自己的 bin 目录。
    /// </summary>
    public static class PlayBuildPaths
    {
        /// <summary>工程内构建根目录名。</summary>
        public const string BuildsFolderName = "Builds";

        /// <summary>编辑器运行目录（AppContext.BaseDirectory）。</summary>
        public static string EditorBaseDirectory
            => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        /// <summary>PlayerHost 模板目录（编辑器构建时由 CopyPlayerHostToOutput 复制）。</summary>
        public static string PlayerHostDirectory => Path.Combine(EditorBaseDirectory, "PlayerHost");

        /// <summary>
        /// 编辑器构建根：通常是 <c>.../bin/Debug</c> 或 <c>.../bin/Release</c>；
        /// 非标准发布目录时回退到运行目录。
        /// </summary>
        public static string EditorBuildRoot => ResolveEditorBuildRoot(EditorBaseDirectory);

        /// <summary>Debug / Release（优先取构建根目录名，回退编译符号）。</summary>
        public static string ConfigurationName
        {
            get
            {
                string name = new DirectoryInfo(EditorBuildRoot).Name;
                if (string.Equals(name, "Debug", StringComparison.OrdinalIgnoreCase)) return "Debug";
                if (string.Equals(name, "Release", StringComparison.OrdinalIgnoreCase)) return "Release";
#if DEBUG
                return "Debug";
#else
                return "Release";
#endif
            }
        }

        /// <summary>
        /// 开发环境中定位 <c>StoneEngine.Player.csproj</c>（自包含发布用）。
        /// 从编辑器运行目录向上找 <c>src/Engine/StoneEngine.Player</c>；找不到返回空串。
        /// <para>终端用户只拿编辑器输出目录时不存在源码，此时应使用默认的框架依赖构建。</para>
        /// </summary>
        public static string ResolvePlayerProjectPath()
        {
            try
            {
                var dir = new DirectoryInfo(EditorBaseDirectory);
                while (dir != null)
                {
                    string candidate = Path.Combine(dir.FullName,
                        "src", "Engine", "StoneEngine.Player", "StoneEngine.Player.csproj");
                    if (File.Exists(candidate)) return candidate;
                    dir = dir.Parent;
                }
            }
            catch { }
            return string.Empty;
        }

        /// <summary>工程内构建根：<c>&lt;projectRoot&gt;/Builds/&lt;configuration&gt;</c>。</summary>
        /// <param name="projectRoot">工程根目录（.smgproj 所在目录）。</param>
        /// <param name="configuration">Debug / Release（为空回退 Debug）。</param>
        public static string ResolveBuildRoot(string projectRoot, string? configuration = null)
        {
            if (string.IsNullOrWhiteSpace(projectRoot))
                throw new ArgumentException("工程根目录不能为空。", nameof(projectRoot));
            string config = string.Equals(configuration, "Release", StringComparison.OrdinalIgnoreCase)
                ? "Release" : "Debug";
            return Path.Combine(Path.GetFullPath(projectRoot), BuildsFolderName, config);
        }

        /// <summary>Play 根目录（暂存 + 正式输出都在这之下）。</summary>
        public static string ResolvePlayRoot(string projectRoot, string? configuration = null)
            => ResolveBuildRoot(projectRoot, configuration);

        /// <summary>暂存目录（构建成功后才原子替换正式输出）。</summary>
        public static string ResolveStagingRoot(string projectRoot, string? configuration = null)
            => Path.Combine(ResolvePlayRoot(projectRoot, configuration), ".staging");

        /// <summary>取默认输出目录：<c>&lt;projectRoot&gt;/Builds/&lt;config&gt;/&lt;项目名&gt;</c>。</summary>
        public static string ResolveOutputDirectory(string projectRoot, string projectName,
            string? configuration = null)
        {
            if (string.IsNullOrWhiteSpace(projectRoot))
                throw new ArgumentException("工程根目录不能为空。", nameof(projectRoot));
            return Path.Combine(ResolvePlayRoot(projectRoot, configuration), SafeProjectName(projectName));
        }

        /// <summary>把任意工程名收敛成合法目录名。</summary>
        public static string SafeProjectName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Game";
            var invalid = Path.GetInvalidFileNameChars();
            var chars = name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
            string cleaned = new string(chars).Trim().TrimEnd('.');
            return string.IsNullOrWhiteSpace(cleaned) ? "Game" : cleaned;
        }

        /// <summary>
        /// 从运行目录向上找 <c>bin/Debug</c> / <c>bin/Release</c>：
        /// 兼容默认 <c>bin/Debug/net8.0-windows</c> 与 <c>dotnet run</c> 的同一路径。
        /// </summary>
        public static string ResolveEditorBuildRoot(string baseDirectory)
        {
            try
            {
                var dir = new DirectoryInfo(baseDirectory);
                while (dir != null)
                {
                    string name = dir.Name;
                    if (string.Equals(name, "Debug", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "Release", StringComparison.OrdinalIgnoreCase))
                    {
                        // 只接受 bin 下的 Debug/Release，避免把项目名恰好叫 Debug 的目录误判
                        if (dir.Parent != null &&
                            string.Equals(dir.Parent.Name, "bin", StringComparison.OrdinalIgnoreCase))
                            return dir.FullName;
                    }
                    dir = dir.Parent;
                }
            }
            catch { /* 路径异常回退 */ }
            return baseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
