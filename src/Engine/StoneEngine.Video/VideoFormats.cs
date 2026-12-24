using System;
using System.IO;

namespace StoneEngine.Video
{
    /// <summary>
    /// 编辑器/资源管线识别的视频扩展名（解码能力由 FFmpeg 决定，不限于此表；
    /// 此表用于资产扫描、清单类型与检查器下拉过滤）。
    /// </summary>
    public static class VideoFormats
    {
        /// <summary>支持的常见视频文件扩展名（小写，含点号）。</summary>
        public static readonly string[] SupportedExtensions =
        {
            ".mp4", ".m4v", ".mov", ".webm", ".mkv", ".avi", ".wmv", ".flv",
            ".mpg", ".mpeg", ".ts", ".m2ts", ".ogv", ".3gp",
        };

        /// <summary>判断路径/文件名是否具有已登记的视频扩展名。</summary>
        public static bool IsSupported(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string ext = Path.GetExtension(path);
            return Array.IndexOf(SupportedExtensions, ext.ToLowerInvariant()) >= 0;
        }
    }
}
