using System;
using System.Collections.Generic;
using System.IO;

namespace GameDemo
{
    /// <summary>
    /// 瓦片地图演示场景的可移植资源定位。
    /// 可以使用环境变量 STONE_SETMX_DIR 指向包含演示 .setmx 的目录；
    /// 否则在工程输出和仓库工具输出目录中查找。不再写死机器绝对路径。
    /// </summary>
    internal static class TilemapDemoAssets
    {
        public static string? FindSetmxDirectory(string assetName)
        {
            var fromEnv = Environment.GetEnvironmentVariable("STONE_SETMX_DIR");
            if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(Path.Combine(fromEnv, assetName)))
                return fromEnv;

            var candidates = new List<string>
            {
                Path.Combine(AppContext.BaseDirectory, "setmxs"),
                Path.Combine(AppContext.BaseDirectory, "Content", "Setmxs"),
                Path.Combine(AppContext.BaseDirectory, "Content", "maps"),
            };

            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "tools", "StoneEngine.TilemapEditor", "bin", "Debug", "net8.0-windows", "setmxs"));
                candidates.Add(Path.Combine(dir.FullName, "templates", "2d-TestProject", "Data", "Content", "maps"));
            }

            foreach (var candidate in candidates)
            {
                if (File.Exists(Path.Combine(candidate, assetName)))
                    return candidate;
            }
            return null;
        }
    }
}
