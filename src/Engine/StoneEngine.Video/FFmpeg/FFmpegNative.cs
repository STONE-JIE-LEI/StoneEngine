using System;
using System.IO;
using FFmpeg.AutoGen;

namespace StoneEngine.Video
{
    /// <summary>
    /// 定位并设置随 <c>Joshooaj.FFmpeg.LGPL.win-x64</c> 包分发的 FFmpeg 动态库目录。
    /// <para>
    /// 引擎是库（不是可执行入口），NuGet 包的模块初始化器不会注入到库工程，因此由本类在首次
    /// 调用 FFmpeg 前显式设置 <see cref="ffmpeg.RootPath"/>。支持三种部署：普通 bin 的
    /// <c>runtimes/win-x64/native</c>、RID 发布扁平目录、以及 <c>STONE_FFMPEG_DIR</c> 覆盖。
    /// </para>
    /// </summary>
    internal static class FFmpegNative
    {
        private static readonly object Gate = new();
        private static bool _initialized;

        public static void EnsureInitialized()
        {
            if (_initialized) return;
            lock (Gate)
            {
                if (_initialized) return;

                string avUtilName = $"avutil-{ffmpeg.LIBAVUTIL_VERSION_MAJOR}.dll";
                string? env = Environment.GetEnvironmentVariable("STONE_FFMPEG_DIR");
                string baseDir = AppContext.BaseDirectory;
                string[] candidates =
                {
                    env ?? string.Empty,
                    Path.Combine(baseDir, "runtimes", "win-x64", "native"),
                    Path.Combine(baseDir, "runtimes", "win", "native"),
                    baseDir,
                };

                foreach (string dir in candidates)
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    try
                    {
                        if (File.Exists(Path.Combine(dir, avUtilName)))
                        {
                            ffmpeg.RootPath = Path.GetFullPath(dir);
                            _initialized = true;
                            return;
                        }
                    }
                    catch
                    {
                        // 尝试下一个候选目录。
                    }
                }

                throw new InvalidOperationException(
                    $"找不到 FFmpeg 运行时（{avUtilName}）。请确认已引用 StoneEngine.Video 的 NuGet 原生包 " +
                    "Joshooaj.FFmpeg.LGPL.win-x64（runtimes/win-x64/native），或设置 STONE_FFMPEG_DIR。");
            }
        }
    }
}
