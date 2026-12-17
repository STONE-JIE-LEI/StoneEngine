using System;
using System.IO;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 定位引擎源码仓库根目录（用于生成新工程的 <c>Directory.Build.props</c>，让脚本工程在没有
    /// <c>STONE_ENGINE_ROOT</c> 环境变量的机器上也能解析引擎 ProjectReference）。
    /// <para>
    /// 查找顺序：环境变量 <c>STONE_ENGINE_ROOT</c> → 从当前程序目录逐级向上寻找
    /// <c>src/Engine/StoneEngine.sln</c>。找不到返回 null（发布后的独立安装目录不强制要求源码）。
    /// </para>
    /// </summary>
    public static class EngineRootLocator
    {
        /// <summary>查找引擎仓库根目录；找不到返回 null。</summary>
        public static string? Find()
        {
            string? env = Environment.GetEnvironmentVariable("STONE_ENGINE_ROOT");
            if (IsEngineRoot(env)) return Path.GetFullPath(env!);

            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (IsEngineRoot(dir.FullName)) return dir.FullName;
                dir = dir.Parent;
            }
            return null;
        }

        /// <summary>指定目录是否为 StoneEngine 仓库根目录。</summary>
        public static bool IsEngineRoot(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            try
            {
                return File.Exists(Path.Combine(dir, "src", "Engine", "StoneEngine.sln"));
            }
            catch
            {
                return false;
            }
        }
    }
}
