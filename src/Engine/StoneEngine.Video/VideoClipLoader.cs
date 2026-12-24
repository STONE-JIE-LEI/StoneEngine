using System;
using System.IO;
using StoneEngine.Core;

namespace StoneEngine.Video
{
    /// <summary>
    /// 资源管理器（<see cref="IAssetLoader{T}"/>）的视频加载器，资产类型为 <see cref="VideoClip"/>。
    /// <para>
    /// 后台阶段只读取字节；主线程构造阶段探测媒体并建立 <see cref="VideoClip"/>。
    /// 本地文件直接以路径打开（不会常驻整段视频字节），内存/嵌入资源则交给剪辑持有。
    /// 加载失败返回 null/抛异常时的行为与其他引擎加载器一致，由 ResourceManager 安全退回。
    /// </para>
    /// </summary>
    public sealed class VideoClipLoader : IAssetLoader<VideoClip>
    {
        /// <inheritdoc/>
        public byte[] LoadBytes(ResourceContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            return ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);
        }

        /// <inheritdoc/>
        public VideoClip Construct(byte[] raw, ResourceContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            if (raw == null || raw.Length == 0) throw new InvalidDataException("视频资产为空。");

            string name = GetAssetName(ctx.Uri);
            if (TryResolveLocalFile(ctx, out string fullPath))
            {
                // 文件在 LoadBytes 之后可能被替换：长度一致且能打开时用路径；否则回退到已加载字节。
                try
                {
                    if (new FileInfo(fullPath).Length == raw.Length)
                        return VideoClip.Open(fullPath, name);
                }
                catch
                {
                    // 回退到内存字节，确保刚读到的 raw 不会白费。
                }
            }
            return VideoClip.FromOwnedBytes(raw, name);
        }

        /// <inheritdoc/>
        public void Release(VideoClip asset)
        {
            asset?.Dispose();
        }

        private static string GetAssetName(string? uri)
        {
            if (string.IsNullOrWhiteSpace(uri)) return "video";
            if (uri!.StartsWith("res:", StringComparison.OrdinalIgnoreCase))
            {
                int slash = uri.LastIndexOf('/');
                return slash >= 0 && slash + 1 < uri.Length ? uri[(slash + 1)..] : uri;
            }
            try { return Path.GetFileNameWithoutExtension(uri); }
            catch { return uri; }
        }

        /// <summary>把资源 URI 解析为本地文件（支持绝对路径与相对 Content 的路径）；res: 资源返回 false。</summary>
        internal static bool TryResolveLocalFile(ResourceContext ctx, out string fullPath)
        {
            fullPath = string.Empty;
            string uri = (ctx.Uri ?? string.Empty).Trim();
            if (uri.Length == 0 || uri.StartsWith("res:", StringComparison.OrdinalIgnoreCase))
                return false;

            try
            {
                string candidate = Path.IsPathRooted(uri)
                    ? uri
                    : Path.Combine(ctx.BaseDirectory ?? Environment.CurrentDirectory, uri);
                string full = Path.GetFullPath(candidate);
                if (!File.Exists(full)) return false;
                fullPath = full;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
