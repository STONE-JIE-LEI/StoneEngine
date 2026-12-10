using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.IO;

namespace StoneEngine.Save.Slots
{
    /// <summary>
    /// 存档缩略图抓取：读取当前后备缓冲 → 缩放 → 存为 PNG。
    /// <para>
    /// <b>调用时机（硬性）</b>：必须在<b>主线程且 Draw 完成之后</b>（<c>EngineGame.Rendering</c> 事件里）。
    /// 在 Update 阶段读后备缓冲会拿到未绘制完/已呈现的内容（黑图或残影）。
    /// </para>
    /// <para>缩略图是"展示用快照"，不参与加载逻辑；抓取失败只告警，不使保存失败。</para>
    /// </summary>
    public static class ThumbnailCapture
    {
        /// <summary>默认缩略图尺寸（16:9）。</summary>
        public const int DefaultWidth = 320;
        public const int DefaultHeight = 180;

        /// <summary>缩略图文件名（相对槽位目录）。</summary>
        public const string FileName = "thumbnail.png";

        /// <summary>
        /// 抓取当前后备缓冲到指定路径。
        /// </summary>
        /// <param name="device">图形设备。</param>
        /// <param name="outputPath">输出 PNG 绝对路径。</param>
        /// <param name="width">缩略图宽。</param>
        /// <param name="height">缩略图高。</param>
        /// <returns>是否成功。</returns>
        public static bool TryCapture(GraphicsDevice device, string outputPath,
            int width = DefaultWidth, int height = DefaultHeight)
        {
            if (device == null) return false;
            try
            {
                int srcW = device.PresentationParameters.BackBufferWidth;
                int srcH = device.PresentationParameters.BackBufferHeight;
                if (srcW <= 0 || srcH <= 0) return false;

                // ① 读后备缓冲（Color[]，长度 = 宽 × 高）
                var pixels = new Color[srcW * srcH];
                device.GetBackBufferData(pixels);

                // ② 转成 RGBA 字节并缩放
                byte[] rgba = ToRgba(pixels);
                byte[] scaled = ScaleRgba(rgba, srcW, srcH, width, height);

                // ③ 落盘 PNG
                using var tex = new Texture2D(device, width, height, mipmap: false, SurfaceFormat.Color);
                tex.SetData(scaled);
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                using var fs = File.Create(outputPath);
                tex.SaveAsPng(fs, width, height);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Save] 缩略图抓取失败：{ex.Message}");
                return false;
            }
        }

        /// <summary>把 Color 数组展开为 RGBA 字节（每像素 4 字节，行优先）。</summary>
        public static byte[] ToRgba(Color[] pixels)
        {
            var bytes = new byte[pixels.Length * 4];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color c = pixels[i];
                int o = i * 4;
                bytes[o] = c.R;
                bytes[o + 1] = c.G;
                bytes[o + 2] = c.B;
                bytes[o + 3] = c.A;
            }
            return bytes;
        }

        /// <summary>
        /// 最近邻缩放 RGBA 像素缓冲（纯函数，不依赖 GPU —— 便于无图形设备的自检）。
        /// </summary>
        /// <param name="src">源 RGBA 字节（长度 = srcW×srcH×4）。</param>
        /// <param name="srcW">源宽。</param>
        /// <param name="srcH">源高。</param>
        /// <param name="dstW">目标宽。</param>
        /// <param name="dstH">目标高。</param>
        /// <returns>目标 RGBA 字节（长度 = dstW×dstH×4）。</returns>
        public static byte[] ScaleRgba(byte[] src, int srcW, int srcH, int dstW, int dstH)
        {
            if (src == null) throw new ArgumentNullException(nameof(src));
            if (srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0)
                throw new ArgumentOutOfRangeException("缩放尺寸必须为正。");
            if (src.Length < srcW * srcH * 4)
                throw new ArgumentException("源缓冲长度不足。", nameof(src));

            var dst = new byte[dstW * dstH * 4];
            // 用定点步进取最近邻，避免浮点累积误差导致的越界
            for (int y = 0; y < dstH; y++)
            {
                int sy = Math.Min(srcH - 1, y * srcH / dstH);
                int srcRow = sy * srcW * 4;
                int dstRow = y * dstW * 4;
                for (int x = 0; x < dstW; x++)
                {
                    int sx = Math.Min(srcW - 1, x * srcW / dstW);
                    int si = srcRow + sx * 4;
                    int di = dstRow + x * 4;
                    dst[di] = src[si];
                    dst[di + 1] = src[si + 1];
                    dst[di + 2] = src[si + 2];
                    dst[di + 3] = src[si + 3];
                }
            }
            return dst;
        }
    }
}
