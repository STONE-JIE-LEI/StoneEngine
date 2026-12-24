using System;

namespace StoneEngine.Video
{
    /// <summary>
    /// 视频剪辑的只读元数据（由解封装/解码器在打开时探测得到）。
    /// </summary>
    /// <param name="Width">视频帧宽度（像素）。</param>
    /// <param name="Height">视频帧高度（像素）。</param>
    /// <param name="Duration">片长；容器未写时长时可能为 <see cref="TimeSpan.Zero"/>。</param>
    /// <param name="FrameRate">平均帧率（帧/秒）；未知时为 0。</param>
    /// <param name="CodecName">视频编码器短名（如 h264/vp9/av1/mpeg4）。</param>
    /// <param name="ContainerFormat">容器短名（如 mov,mp4,m4a,3gp,3g2,mj2 / matroska,webm / avi）。</param>
    /// <param name="BitRate">容器总码率（bit/s）；未知时为 0。</param>
    /// <param name="HasAudio">容器是否含音频轨；有音轨时 <see cref="VideoPlayer"/> 会尝试解码并同步播放。</param>
    public sealed record VideoInfo(
        int Width,
        int Height,
        TimeSpan Duration,
        double FrameRate,
        string CodecName,
        string ContainerFormat,
        long BitRate,
        bool HasAudio);
}
