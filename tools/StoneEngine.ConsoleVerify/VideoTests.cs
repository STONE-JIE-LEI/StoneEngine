using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine.Audio;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Data;
using StoneEngine.Modules;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Resources;
using StoneEngine.SceneAssets;
using StoneEngine.Video;
using AssetKind = StoneEngine.Editor.Data.AssetCatalog.AssetKind;

namespace StoneEngine.ConsoleVerify
{
    /// <summary>
    /// 视频模块无窗口回归（VIDEO）：真实 FFmpeg 解码/Seek 多容器矩阵、内存来源、
    /// 播放器状态机/循环/倍速/事件、资源加载器/清单别名/场景绑定与资源引用计数、
    /// 以及模块目录/编辑器资产分类接入。不依赖 GraphicsDevice（纹理上传在真实引擎运行期验证）。
    /// </summary>
    internal static class VideoVerification
    {
        public static void Run(Action<bool, string, string> check)
        {
            string fixtures = Path.Combine(AppContext.BaseDirectory, "TestAssets", "Video");
            (string File, string Codec, bool HasAudio)[] matrix =
            {
                ("sample.mp4", "mpeg4", false),
                ("sample_h264_aac.mp4", "h264", true),
                ("sample.mov", "mpeg4", false),
                ("sample.webm", "vp9", false),
                ("sample.mkv", "mpeg2video", false),
                ("sample.avi", "mjpeg", false),
                ("sample.wmv", "wmv2", false),
                ("sample.flv", "flv", false),
                ("sample.ts", "mpeg2video", false),
            };

            foreach (var entry in matrix)
            {
                string path = Path.Combine(fixtures, entry.File);
                try
                {
                    using var clip = VideoClip.Open(path);
                    VideoInfo info = clip.Info;
                    bool meta = info.Width == 160 && info.Height == 90
                        && Math.Abs(info.Duration.TotalSeconds - 1.5) <= 0.06
                        && Math.Abs(info.FrameRate - 30.0) <= 0.1
                        && string.Equals(info.CodecName, entry.Codec, StringComparison.OrdinalIgnoreCase)
                        && info.HasAudio == entry.HasAudio
                        && !string.IsNullOrEmpty(info.ContainerFormat);
                    check(meta, $"VIDEO01 {entry.File} 元数据探测（160x90 / 1.5s / 30fps / {entry.Codec} / audio={entry.HasAudio}）",
                        $"{info.Width}x{info.Height} {info.Duration.TotalSeconds:F3}s {info.FrameRate:F2}fps codec={info.CodecName} fmt={info.ContainerFormat} hasAudio={info.HasAudio}");

                    using var decoder = clip.CreateDecoder();
                    int frames = 0, distinctHashes = 0, alphaOk = 0;
                    long previousSum = long.MinValue;
                    double previousTs = -1.0;
                    bool monotonic = true, sizeOk = true, peekOk = true;
                    while (decoder.TryReadNextFrame(out VideoFrame frame))
                    {
                        if (frame.Width != 160 || frame.Height != 90 || frame.Pixels.Length != 160 * 90 * 4)
                            sizeOk = false;
                        if (frame.Timestamp.TotalSeconds + 0.0001 < previousTs) monotonic = false;
                        previousTs = frame.Timestamp.TotalSeconds;

                        // 每帧都是 RGBA8：检查 alpha 通道抽样为 255。
                        ReadOnlySpan<byte> span = frame.Pixels.Span;
                        if (span[3] == 255 && span[span.Length - 1] == 255) alphaOk++;

                        // 简单的像素内容指纹（每 97 字节采样一次），避免依赖易失的完整像素缓冲。
                        long hash = 1469598103934665603L;
                        for (int i = 0; i < span.Length; i += 97) hash = (hash ^ span[i]) * 1099511628211L;
                        if (hash != previousSum) distinctHashes++;
                        previousSum = hash;
                        frames++;
                        if (frames > 600) { peekOk = false; break; }
                    }
                    bool eofStable = !decoder.TryReadNextFrame(out _) && !decoder.TryPeekNextFrameTimestamp(out _);
                    check(frames == 45 && sizeOk && monotonic && alphaOk == frames && distinctHashes >= 4 && eofStable,
                        $"VIDEO02 {entry.File} 顺序解码 45 帧 / RGBA8888 / 时间戳单调 / 内容随帧变化 / EOF 稳定",
                        $"frames={frames} sizeOk={sizeOk} monotonic={monotonic} alphaOk={alphaOk} hashes={distinctHashes} eofStable={eofStable}");

                    bool seekOk = decoder.Seek(TimeSpan.FromSeconds(0.75), out VideoFrame middle);
                    double middleTs = middle.Timestamp.TotalSeconds;
                    bool atTarget = middleTs <= 0.7506 && middleTs >= 0.70;
                    bool peekNext = decoder.TryPeekNextFrameTimestamp(out TimeSpan nextTs);
                    bool readNext = decoder.TryReadNextFrame(out VideoFrame nextFrame);
                    bool sequential = peekNext && readNext && Math.Abs(nextFrame.Timestamp.TotalSeconds - nextTs.TotalSeconds) < 0.0006
                        && nextFrame.Timestamp > middle.Timestamp;
                    bool back0 = decoder.Seek(TimeSpan.Zero, out VideoFrame first)
                        && first.Timestamp.TotalSeconds <= 0.0006;
                    check(seekOk && atTarget && sequential && back0,
                        $"VIDEO03 {entry.File} 任意 Seek（回退关键帧→精确目标帧）、预读/读下一帧、回片头",
                        $"seek={seekOk} ts={middleTs:F3} peek={peekNext}/{nextTs.TotalSeconds:F3} read={readNext} back0={back0}");
                }
                catch (Exception ex)
                {
                    check(false, $"VIDEO01-03 {entry.File} 解码异常", ex.GetType().Name + ": " + ex.Message);
                }
            }

            // 内存来源（资源加载器/res: 回退路径）。
            try
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(fixtures, "sample.mp4"));
                using var memoryClip = VideoClip.FromBytes(bytes, "probe.memory");
                using var memoryDecoder = memoryClip.CreateDecoder();
                bool ok = memoryClip.Info.Width == 160 && memoryDecoder.TryReadNextFrame(out VideoFrame f)
                    && f.Width == 160 && f.Width * f.Height * 4 == f.Pixels.Length
                    && memoryDecoder.Seek(TimeSpan.FromSeconds(0.5), out var mf) && mf.Timestamp.TotalSeconds <= 0.5006;
                check(ok, "VIDEO04 内存字节创建 VideoClip（临时来源解码/Seek/释放）", $"name={memoryClip.Name}");
            }
            catch (Exception ex) { check(false, "VIDEO04 内存来源异常", ex.ToString()); }

            // 音频轨解码（VIDEO05 夹具含 440Hz AAC 音轨；sample.mp4 无音频轨）。
            try
            {
                using var aacClip = VideoClip.Open(Path.Combine(fixtures, "sample_h264_aac.mp4"));
                var audioNode = new Node("VideoAudioProbe");
                var audioPlayer = audioNode.AddComponent<MediaPlayer>();
                audioPlayer.LoadClip(aacClip);
                byte[]? pcm = audioPlayer.DecodedAudioPcm;
                int activeSamples = 0, peak = 0;
                if (pcm != null)
                {
                    for (int i = 0; i + 1 < pcm.Length; i += 2)
                    {
                        short sample = (short)(pcm[i] | (pcm[i + 1] << 8));
                        int magnitude = Math.Abs((int)sample);
                        if (magnitude > 200) activeSamples++;
                        if (magnitude > peak) peak = magnitude;
                    }
                }
                bool audioOk = aacClip.Info.HasAudio && audioPlayer.HasPlayableAudio && pcm != null
                    && Math.Abs(audioPlayer.AudioDuration.TotalSeconds - 1.5) <= 0.15
                    && activeSamples > 1000 && peak > 1000;
                check(audioOk, "VIDEO04A 音频轨解码：AAC → 48kHz 立体声 S16 PCM（非静音 440Hz 正弦）",
                    $"pcmBytes={pcm?.Length ?? 0} duration={audioPlayer.AudioDuration.TotalSeconds:F3}s activeSamples={activeSamples} peak={peak}");
                audioNode.RemoveComponent<MediaPlayer>();

                using var silentClip = VideoClip.Open(Path.Combine(fixtures, "sample.mp4"));
                var silentNode = new Node("VideoSilentProbe");
                var silentPlayer = silentNode.AddComponent<MediaPlayer>();
                silentPlayer.LoadClip(silentClip);
                bool silentOk = !silentClip.Info.HasAudio && !silentPlayer.HasPlayableAudio
                    && silentPlayer.AudioDuration == TimeSpan.Zero && silentPlayer.DecodedAudioPcm == null;
                check(silentOk, "VIDEO04B 无音频轨视频：HasPlayableAudio=false、音频时长 0、不创建音频输出",
                    $"pcmBytes={silentPlayer.DecodedAudioPcm?.Length ?? 0}");
                silentNode.RemoveComponent<MediaPlayer>();
            }
            catch (Exception ex) { check(false, "VIDEO04A-B 音频解码异常", ex.ToString()); }

            // 播放器状态机（无 GraphicsDevice：不上传 GPU 纹理，仅解码/呈现状态）。
            try
            {
                using var clip = VideoClip.Open(Path.Combine(fixtures, "sample.mp4"));
                var node = new Node("VideoPlayerProbe");
                var player = node.AddComponent<MediaPlayer>();
                player.PlayOnStart = false;
                int presentedEvents = 0;
                player.FramePresented += (_, _) => presentedEvents++;
                player.LoadClip(clip);
                bool loaded = player.PlaybackState == VideoPlaybackState.Stopped
                    && player.HasPresentedFrame && player.PresentedFrameCount >= 1
                    && player.LastFrameTimestamp <= TimeSpan.FromMilliseconds(1)
                    && player.CurrentFrameTexture == null
                    && ReferenceEquals(player.Clip, clip);
                check(loaded, "VIDEO05 VideoPlayer.LoadClip 停在首帧、未播放、无头环境不建纹理", $"state={player.PlaybackState}");

                int baseEvents = presentedEvents;
                player.Play();
                for (int i = 0; i < 30; i++) player.Advance(TimeSpan.FromSeconds(1.0 / 30.0));
                double p1 = player.PositionSeconds;
                bool playing = player.IsPlaying && Math.Abs(p1 - 1.0) <= 0.03
                    && player.LastFrameTimestamp.TotalSeconds <= p1 + 0.001
                    && player.LastFrameTimestamp.TotalSeconds >= p1 - 0.06
                    && presentedEvents - baseEvents >= 25;
                check(playing, "VIDEO06 播放推进 1 秒：播放时钟/当前帧时间戳/FramePresented 事件", $"pos={p1:F3} last={player.LastFrameTimestamp.TotalSeconds:F3} events={presentedEvents}");

                player.Pause();
                double pausedAt = player.PositionSeconds;
                int eventsAtPause = presentedEvents;
                player.Advance(TimeSpan.FromSeconds(1.0));
                check(player.IsPaused && player.PositionSeconds == pausedAt && presentedEvents == eventsAtPause,
                    "VIDEO07 Pause 保持进度/当前帧且不继续解码", $"pos={player.PositionSeconds:F3}");
                player.PlaybackSpeed = 2f;
                player.Play();
                player.Advance(TimeSpan.FromMilliseconds(250));
                double delta2x = player.PositionSeconds - pausedAt;
                check(Math.Abs(delta2x - 0.5) <= 0.02, "VIDEO08 PlaybackSpeed=2 时 250ms 推进 0.5s", $"delta={delta2x:F3}");
                player.PlaybackSpeed = 1f;

                player.SeekSeconds(0.4);
                bool seekWhilePlaying = player.IsPlaying && player.PositionSeconds == 0.4
                    && Math.Abs(player.LastFrameTimestamp.TotalSeconds - 0.4) <= 0.04;
                check(seekWhilePlaying, "VIDEO09 播放中 Seek(0.4s)：保持播放状态并立即显示目标帧", $"last={player.LastFrameTimestamp.TotalSeconds:F3}");
                player.Stop();
                check(player.PlaybackState == VideoPlaybackState.Stopped && player.PositionSeconds == 0
                    && player.LastFrameTimestamp == TimeSpan.Zero, "VIDEO10 Stop 回到 Stopped/片头首帧", $"last={player.LastFrameTimestamp.TotalSeconds:F3}");

                // 循环：0 + 1.7s 在 1.5s 片长处回绕到 0.2s，状态仍为 Playing。
                player.Loop = true;
                player.Play();
                player.Advance(TimeSpan.FromSeconds(1.7));
                bool looped = player.IsPlaying && Math.Abs(player.PositionSeconds - 0.2) <= 0.0001
                    && player.LastFrameTimestamp.TotalSeconds <= 0.201
                    && player.LastFrameTimestamp.TotalSeconds >= 0.16;
                check(looped, "VIDEO11 Loop 回绕：1.7s → 0.2s 且继续播放", $"pos={player.PositionSeconds:F3} last={player.LastFrameTimestamp.TotalSeconds:F3}");

                // 非循环到片尾。
                player.Loop = false;
                player.SeekSeconds(1.2);
                player.Play();
                player.Advance(TimeSpan.FromSeconds(1.0));
                bool ended = player.HasEnded && !player.IsPlaying
                    && Math.Abs(player.PositionSeconds - 1.5) <= 0.0001
                    && player.LastFrameTimestamp.TotalSeconds >= 1.45;
                check(ended, "VIDEO12 非循环播到片尾 → Ended，停在最后可见帧（约 1.467s）", $"state={player.PlaybackState} pos={player.PositionSeconds:F3} last={player.LastFrameTimestamp.TotalSeconds:F3}");
                player.SeekSeconds(0.5);
                bool seekFromEnd = player.IsPaused && Math.Abs(player.LastFrameTimestamp.TotalSeconds - 0.5) <= 0.04;
                check(seekFromEnd, "VIDEO13 片尾 Seek 回中间 → Paused 并显示目标帧", $"state={player.PlaybackState} last={player.LastFrameTimestamp.TotalSeconds:F3}");
                player.Play();
                bool replay = player.IsPlaying && player.PositionSeconds == 0.5;
                check(replay, "VIDEO14 从暂停处继续 Play（不重置进度）", $"state={player.PlaybackState} pos={player.PositionSeconds:F3}");
                player.Pause();
                player.Play();
                player.Advance(TimeSpan.FromSeconds(1.0));
                bool ended2 = player.HasEnded;
                player.Play();
                bool endedReplay = ended2 && player.IsPlaying && player.PositionSeconds == 0
                    && player.LastFrameTimestamp.TotalSeconds <= 0.001;
                check(endedReplay, "VIDEO15 Ended 后再次 Play：从头开始", $"pos={player.PositionSeconds:F3} state={player.PlaybackState}");

                int orderChanges = 0;
                player.UpdateOrderChanged += (_, _) => orderChanges++;
                player.UpdateOrder = 42;
                check(player.UpdateOrder == 42 && orderChanges == 1, "VIDEO16 IUpdatableSettings.UpdateOrder 与事件", $"order={player.UpdateOrder}");
                player.PlaybackSpeed = 100f;
                bool speedClamped = Math.Abs(player.PlaybackSpeed - 8f) < 0.0001f;
                player.PlaybackSpeed = -1f;
                bool speedClamped0 = player.PlaybackSpeed == 0f;
                check(speedClamped && speedClamped0, "VIDEO17 PlaybackSpeed 范围钳制（0–8）", "ok");

                node.RemoveComponent<MediaPlayer>();
                check(!player.IsPlaying && player.Clip == null, "VIDEO18 移除组件释放解码器并清空剪辑引用", $"state={player.PlaybackState}");
            }
            catch (Exception ex) { check(false, "VIDEO05-18 播放器状态机异常", ex.ToString()); }

            // 资源管理器加载器 + 清单别名 + SceneVideoBinder + 引用计数。
            try
            {
                string path = Path.Combine(fixtures, "sample.mp4");
                check(ManifestParser.TryResolveAlias("VideoClip", out Type aliasType) && aliasType == typeof(VideoClip),
                    "VIDEO19 ManifestParser VideoClip 别名为 VideoClip 类型", aliasType?.FullName ?? "<null>");

                var rm = new ResourceManager { AllowAbsoluteUris = true };
                rm.Initialize();
                var manifest = new AssetManifest
                {
                    basePath = "",
                    assets = new List<AssetManifestEntry>
                    {
                        new() { name = "video/manifest_probe", type = "VideoClip", uri = path },
                    },
                };
                ManifestParser.Apply(manifest, rm);
                VideoClip loaded = rm.Load<VideoClip>("video/manifest_probe");
                bool loadedViaManifest = loaded != null && loaded.Info.Width == 160 && loaded.Info.CodecName == "mpeg4";
                using var probeDecoder = loaded.CreateDecoder();
                bool firstFrame = probeDecoder.TryReadNextFrame(out VideoFrame ff) && ff.Width == 160;
                check(loadedViaManifest && firstFrame, "VIDEO20 ResourceManager.Initialize→模块钩子→VideoClipLoader→assets.json 清单类型加载",
                    $"clip={loaded?.Name} codec={loaded?.Info.CodecName}");
                rm.Release("video/manifest_probe");
                check(loaded.IsDisposed, "VIDEO21 ResourceManager.Release 归零后释放 VideoClip", $"disposed={loaded.IsDisposed}");

                // SceneVideoBinder + PlayOnStart + 组件释放时自动归还一次资源引用。
                rm.Register<VideoClip>("video/bind_probe", path);
                var node2 = new Node("VideoBindProbe");
                node2.Enabled = true;
                var player2 = node2.AddComponent<MediaPlayer>();
                player2.PlayOnStart = true;
                player2.ClipName = "video/bind_probe";
                bool bound = SceneVideoBinder.BindOne(rm, player2);
                VideoClip boundClip = player2.Clip!;
                bool boundState = bound && boundClip != null && player2.LoadedResourceName == "video/bind_probe"
                    && player2.ClipName == "video/bind_probe" && player2.HasPresentedFrame;
                check(boundState, "VIDEO22 SceneVideoBinder 按 ClipName 装载并绑定播放器", $"bound={bound} loaded={player2.LoadedResourceName}");
                bool idempotent = SceneVideoBinder.BindOne(rm, player2) && ReferenceEquals(player2.Clip, boundClip)
                    && player2.PresentedFrameCount == 1;
                check(idempotent, "VIDEO23 重复 BindOne 幂等（不重复装载/不重播首帧）", $"count={player2.PresentedFrameCount}");
                player2.Enabled = true;
                check(player2.IsPlaying && player2.PlaybackState == VideoPlaybackState.Playing,
                    "VIDEO24 PlayOnStart 在组件启用后自动播放", $"state={player2.PlaybackState}");
                player2.ClipName = null;
                check(player2.Clip == null && boundClip.IsDisposed && !player2.IsPlaying,
                    "VIDEO25 清空 ClipName 卸载当前视频并 Release 资源引用",
                    $"clipNull={player2.Clip == null} disposed={boundClip.IsDisposed} state={player2.PlaybackState}");
                player2.ClipName = "video/bind_probe";
                bool reboundBound = SceneVideoBinder.BindOne(rm, player2);
                VideoClip reboundClip = player2.Clip!;
                bool rebound = reboundBound && reboundClip != null && player2.IsPlaying;
                node2.RemoveComponent<MediaPlayer>();
                check(rebound && reboundClip.IsDisposed && !player2.IsPlaying && player2.Clip == null,
                    "VIDEO26 组件移除自动 Release 资源引用并清空剪辑（VideoClip 被 ResourceManager 回收）",
                    $"rebound={rebound} disposed={reboundClip?.IsDisposed} state={player2.PlaybackState}");
                rm.Clear();
            }
            catch (Exception ex) { check(false, "VIDEO19-26 资源/绑定集成异常", ex.ToString()); }

            // 模块目录、场景属性/场景方法、编辑器资产管线。
            try
            {
                var def = EngineModuleCatalog.Find("video");
                bool catalog = EngineModuleIds.Video == "video" && def != null && def.AssemblyName == "StoneEngine.Video"
                    && !def.Required && EngineModuleCatalog.OptionalIds.Contains("video")
                    && EngineModuleCatalog.ResolveEnabled(new[] { "video" }).SequenceEqual(
                        new[] { "rendering", "script", "resources", "audio", "video" })
                    && EngineModuleCatalog.Validate(new[] { "rendering", "script", "resources", "video" })
                        .Any(e => e.Contains("audio"))
                    && EngineModuleCatalog.GetScriptAssemblies(new[] { "video" }).Contains("StoneEngine.Video")
                    && EngineModuleCatalog.Validate(new[] { "rendering", "script", "resources", "audio", "video" }).Count == 0;
                check(catalog, "VIDEO27 模块目录：video 可选模块、闭包/校验/脚本程序集映射", $"assembly={def?.AssemblyName}");
                check(EngineModuleRegistry.Find("video") is VideoEngineModule,
                    "VIDEO28 程序集模块初始化器自注册 VideoEngineModule", "registered");

                var props = ScenePropertyReflection.GetProperties(typeof(VideoPlayer));
                var clipProp = props.FirstOrDefault(p => p.Name == nameof(VideoPlayer.ClipName));
                bool propOk = clipProp != null && clipProp.AssetType == ScenePropertyAssetType.Video;
                bool otherProps = props.Any(p => p.Name == nameof(VideoPlayer.PlayOnStart))
                    && props.Any(p => p.Name == nameof(VideoPlayer.Loop))
                    && props.Any(p => p.Name == nameof(VideoPlayer.PlaybackSpeed))
                    && props.Any(p => p.Name == nameof(VideoPlayer.UpdateOrder));
                check(propOk && otherProps, "VIDEO29 VideoPlayer 基类场景属性：ClipName=Video 资产类型 + 自动播放/循环/速度/更新顺序",
                    $"props=[{string.Join(",", props.Select(p => p.Name).Where(n => n.StartsWith("Clip") || n.StartsWith("Play") || n.StartsWith("Loop")))}]");

                var methods = SceneMethodReflection.GetMethods(typeof(VideoPlayer)).Select(m => m.Name).ToList();
                check(methods.Contains(nameof(VideoPlayer.Play)) && methods.Contains(nameof(VideoPlayer.Pause))
                    && methods.Contains(nameof(VideoPlayer.Stop)),
                    "VIDEO30 VideoPlayer 基类检查器场景方法：Play/Pause/Stop", string.Join(",", methods));

                bool baseContract = typeof(VideoPlayer).IsAbstract
                    && typeof(Sprite).IsAssignableFrom(typeof(VideoPlayer))
                    && typeof(VideoPlayer).GetCustomAttributes(typeof(UniqueComponentAttribute), false).Length == 0;
                var testRegistry = new SceneComponentRegistry();
                int scanned = testRegistry.ScanAssembly(typeof(VideoPlayer).Assembly);
                bool baseNotRegistered = testRegistry.Resolve(typeof(VideoPlayer).FullName!) == null;
                bool mediaRegistered = testRegistry.Resolve(typeof(MediaPlayer).FullName!) == typeof(MediaPlayer);
                bool baseRegisterRejected = false;
                try { testRegistry.Register(typeof(VideoPlayer)); }
                catch (ArgumentException) { baseRegisterRejected = true; }
                check(baseContract && baseNotRegistered && mediaRegistered && baseRegisterRejected && scanned == 1,
                    "VIDEO31 VideoPlayer 为抽象基类且不进入「添加组件」列表；MediaPlayer 是唯一可添加的视频播放入口",
                    $"abstract={typeof(VideoPlayer).IsAbstract} scanned={scanned} baseRegistered={!baseNotRegistered} mediaRegistered={mediaRegistered}");

                bool editorKinds = AssetCatalog.ClassifyExtension(".mp4") == AssetKind.Video
                    && AssetCatalog.ClassifyExtension(".webm") == AssetKind.Video
                    && AssetCatalog.ClassifyExtension(".mkv") == AssetKind.Video
                    && AssetCatalog.ClassifyExtension(".mov") == AssetKind.Video
                    && AssetCatalog.ClassifyExtension(".avi") == AssetKind.Video
                    && AssetKindRegistry.ManifestType(AssetKind.Video) == "VideoClip"
                    && AssetKindRegistry.RuntimeType(AssetKind.Video) == typeof(VideoClip)
                    && AssetEditorRegistry.ToAssetKind(ScenePropertyAssetType.Video) == AssetKind.Video
                    && VideoFormats.SupportedExtensions.All(ext => AssetKindRegistry.Classify(ext) == AssetKind.Video)
                    && AssetKindRegistry.ValidateConsistency().Count == 0;
                check(editorKinds, "VIDEO32 编辑器资产管线：视频扩展名→AssetKind.Video→清单 VideoClip→检查器下拉",
                    $"exts={VideoFormats.SupportedExtensions.Length}");

                // ---- MediaPlayer：VideoPlayer + AudioSource 组合组件（唯一、视频/音频设置分组） ----
                using var mediaClip = VideoClip.Open(Path.Combine(fixtures, "sample_h264_aac.mp4"));
                var mediaNode = new Node("MediaPlayerProbe");
                var media = mediaNode.AddComponent<MediaPlayer>();
                bool isVideoPlayer = media is VideoPlayer;
                bool mediaUnique = typeof(MediaPlayer).GetCustomAttributes(typeof(UniqueComponentAttribute), false).Length == 1;
                bool duplicateBlocked = false;
                try { mediaNode.AddComponent<MediaPlayer>(); }
                catch (InvalidOperationException) { duplicateBlocked = true; }
                check(isVideoPlayer && mediaUnique && duplicateBlocked,
                    "VIDEO33 MediaPlayer：继承 VideoPlayer、[UniqueComponent]、同节点禁止重复添加 MediaPlayer",
                    $"isVideo={isVideoPlayer} attr={mediaUnique} blocked={duplicateBlocked}");

                media.PlayOnStart = false;
                media.LoadClip(mediaClip);
                bool mediaDefaults = media.HasPlayableAudio && Math.Abs(media.AudioDuration.TotalSeconds - 1.5) <= 0.15
                    && media.Category == AudioCategoryName.SFX && media.Volume == 1f && media.Pitch == 0f
                    && media.Pan == 0f && !media.Spatialized3D && media.MinDistance == 100f
                    && media.MaxDistance == 1000f && media.PanRange == 960f;
                check(mediaDefaults, "VIDEO34 MediaPlayer 装载视频：视频/音频轨分离解码，音频属性与 AudioSource 默认值一致",
                    $"audio={media.AudioDuration.TotalSeconds:F3}s category={media.Category} vol={media.Volume}");

                var mediaProps = ScenePropertyReflection.GetProperties(typeof(MediaPlayer));
                var audioSourceProps = ScenePropertyReflection.GetProperties(typeof(AudioSource))
                    .Where(p => p.Category == "Audio").Select(p => p.Name).ToList();
                var mediaPropNames = mediaProps.Select(p => p.Name).ToList();
                string[] expectedAudioGroup = { "Volume", "Category", "Pitch", "Pan", "Spatialized3D", "MinDistance", "MaxDistance", "PanRange" };
                bool audioGroupOk = expectedAudioGroup.All(n => mediaProps.Any(p => p.Name == n && p.Category == "Audio"))
                    && mediaProps.Any(p => p.Name == nameof(MediaPlayer.ClipName) && p.Category == "Video")
                    && mediaProps.Any(p => p.Name == nameof(MediaPlayer.PlaybackSpeed) && p.Category == "Video")
                    && audioSourceProps.All(n => mediaPropNames.Contains(n));
                check(audioGroupOk, "VIDEO35 MediaPlayer 场景属性分组：Video（ClipName/PlaybackSpeed…）与 Audio（AudioSource 全部音频属性）",
                    $"video=[{string.Join(",", mediaProps.Where(p => p.Category == "Video").Select(p => p.Name))}] audio=[{string.Join(",", mediaProps.Where(p => p.Category == "Audio").Select(p => p.Name))}]");

                media.Pitch = 2f; media.Pan = -3f; media.MinDistance = -5f; media.MaxDistance = 10f; media.PanRange = 0f;
                bool clamped = media.Pitch == 1f && media.Pan == -1f && media.MinDistance == 0f
                    && media.MaxDistance >= media.MinDistance && media.PanRange == 1f;
                media.Pitch = 0f; media.Pan = 0f; media.MinDistance = 100f; media.MaxDistance = 1000f; media.PanRange = 960f;
                check(clamped, "VIDEO36 MediaPlayer 音频属性范围钳制（Pitch/Pan/MinDistance/MaxDistance/PanRange）",
                    $"pitch={media.Pitch} pan={media.Pan} min={media.MinDistance} max={media.MaxDistance} range={media.PanRange}");

                media.Play();
                for (int i = 0; i < 15; i++) media.Advance(TimeSpan.FromSeconds(1.0 / 30.0));
                bool mediaPlaying = media.IsPlaying && Math.Abs(media.PositionSeconds - 0.5) <= 0.03 && media.HasPresentedFrame;
                media.Pause();
                double pausedPos = media.PositionSeconds;
                media.Advance(TimeSpan.FromSeconds(0.5));
                bool mediaPaused = media.IsPaused && media.PositionSeconds == pausedPos;
                media.SeekSeconds(0.25);
                media.Play();
                media.Loop = true;
                media.Advance(TimeSpan.FromSeconds(1.4));
                bool mediaLoop = media.IsPlaying && Math.Abs(media.PositionSeconds - 0.15) <= 0.02;
                media.Stop();
                bool mediaStopped = media.PlaybackState == VideoPlaybackState.Stopped && media.PositionSeconds == 0;
                check(mediaPlaying && mediaPaused && mediaLoop && mediaStopped,
                    "VIDEO37 MediaPlayer 继承视频状态机：Play/Advance/Pause/Seek/Loop/Stop",
                    $"playing={mediaPlaying} paused={mediaPaused} loop={mediaLoop} stopped={mediaStopped}");

                int scannedMedia = new SceneComponentRegistry().ScanAssembly(typeof(MediaPlayer).Assembly);
                mediaNode.RemoveComponent<MediaPlayer>();
                check(media.Clip == null && !media.IsPlaying && !media.IsAudioPlaying && scannedMedia == 1,
                    "VIDEO38 MediaPlayer 是唯一被扫描注册的视频播放组件，移除后清空剪辑/停止音频引用",
                    $"scanned={scannedMedia} clipNull={media.Clip == null}");
            }
            catch (Exception ex) { check(false, "VIDEO27-38 目录/场景/编辑器/MediaPlayer 元数据异常", ex.ToString()); }

            // 时间缩放：PCM 重采样读取器（任意正速率；音频设备不再受 XAudio2 Pitch 0.5–2× 限制）。
            try
            {
                using var rateClip = VideoClip.Open(Path.Combine(fixtures, "sample_h264_aac.mp4"));
                byte[] pcm = rateClip.GetOrDecodeAudioPcm()!;
                int sourceFrames = pcm.Length / FFmpegAudioDecoder.BytesPerFrame;
                // 统计 0.25s 真实输出的过零次数（输出采样率恒为 48k）：音调频率应随速率等比例增减。
                int quarterSecondSourceFrames = FFmpegAudioDecoder.OutputSampleRate / 4;
                // 统一统计「0.25s 真实输出」的过零次数（输出采样率恒为 48k）：速率越低，音调越低、过零越少。
                var r025 = ReadResampled(pcm, 0.25, quarterSecondSourceFrames);
                var r05 = ReadResampled(pcm, 0.5, quarterSecondSourceFrames);
                var r1 = ReadResampled(pcm, 1.0, quarterSecondSourceFrames);
                var r2 = ReadResampled(pcm, 2.0, quarterSecondSourceFrames);
                bool framesOk = r1.Frames == sourceFrames
                    && Math.Abs(r05.Frames - sourceFrames * 2) <= 2
                    && Math.Abs(r025.Frames - sourceFrames * 4) <= 4
                    && Math.Abs(r2.Frames - sourceFrames / 2) <= 2;
                bool exactRate1 = r1.FirstChunk.Length == Math.Min(19200, pcm.Length)
                    && r1.FirstChunk.AsSpan().SequenceEqual(pcm.AsSpan(0, r1.FirstChunk.Length));
                bool toneOk = r1.Crossings >= 150 && r1.Crossings <= 320
                    && Math.Abs(r05.Crossings * 2 - r1.Crossings) <= Math.Max(16, r1.Crossings * 0.18)
                    && Math.Abs(r025.Crossings * 4 - r1.Crossings) <= Math.Max(24, r1.Crossings * 0.30)
                    && Math.Abs(r2.Crossings / 2 - r1.Crossings) <= Math.Max(20, r1.Crossings * 0.20);
                var offsetReader = new PcmResamplingReader(pcm, 0.75, 1.0);
                byte[]? offsetChunk = offsetReader.ReadChunk(4800);
                int offsetBytes = (int)(0.75 * FFmpegAudioDecoder.OutputSampleRate) * FFmpegAudioDecoder.BytesPerFrame;
                bool offsetOk = offsetChunk != null && offsetChunk.Length == 4800 * FFmpegAudioDecoder.BytesPerFrame
                    && offsetChunk.AsSpan().SequenceEqual(pcm.AsSpan(offsetBytes, offsetChunk.Length));
                check(framesOk && exactRate1 && toneOk && offsetOk,
                    "VIDEO39 PCM 重采样读取器：0.25×/0.5×/1×/2× 输出帧数、440Hz 音调随速率变化、原速零重采样与起始定位",
                    $"frames(0.25/0.5/1/2)={r025.Frames}/{r05.Frames}/{r1.Frames}/{r2.Frames} source={sourceFrames}; zeroCrossings={r025.Crossings}/{r05.Crossings}/{r1.Crossings}/{r2.Crossings}");
            }
            catch (Exception ex) { check(false, "VIDEO39 时间缩放重采样异常", ex.ToString()); }

            // 时间缩放：NodeTree 把「场景基因子 × 节点层级累计因子」通知给 ITimeScaleAware，
            // 并保证视频 Advance 收到的 GameTime 与之一致；音频重采样读取器按 EffectivePlaybackRate 生成。
            try
            {
                using var scaleClip = VideoClip.Open(Path.Combine(fixtures, "sample_h264_aac.mp4"));
                var tree = new NodeTree();
                var scaleNode = tree.CreateNode("TimeScaleProbe");
                var scaled = scaleNode.AddComponent<MediaPlayer>();
                scaled.PlayOnStart = false;
                scaled.Enabled = true; // 独立 NodeTree（无 Scene/OwnerScene）中组件不会被场景初始化链自动启用
                scaled.LoadClip(scaleClip);
                scaled.Play();
                bool startOk = scaled.IsPlaying && scaled.EffectiveTimeScale == 1f && scaled.EffectivePlaybackRate == 1f;

                // 节点 TimeScale=0.5：1s 更新 → 视频时钟只前进 0.5s，通知因子=0.5。
                scaleNode.TimeScale = 0.5f;
                tree.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(1.0)), 1.0f);
                bool halfOk = Math.Abs(scaled.EffectiveTimeScale - 0.5f) < 1e-4f
                    && Math.Abs(scaled.EffectivePlaybackRate - 0.5f) < 1e-4f
                    && Math.Abs(scaled.PositionSeconds - 0.5) <= 0.02;

                // PlaybackSpeed=2：有效速率 = 2×0.5 = 1；0.5s 更新内节点时间为 0.25s → 视频推进 0.5s。
                scaled.PlaybackSpeed = 2f;
                tree.Update(new GameTime(TimeSpan.FromSeconds(1.0), TimeSpan.FromSeconds(0.5)), 1.0f);
                bool speedOk = Math.Abs(scaled.EffectivePlaybackRate - 1.0f) < 1e-4f
                    && Math.Abs(scaled.PositionSeconds - 1.0) <= 0.02;

                // 场景基因子：传入 GameTime 已按 0.25× 场景缩放；节点 0.5× → 总因子 0.125×，速率 0.25×。
                tree.Update(new GameTime(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(0.25)), 0.25f);
                bool sceneBaseOk = Math.Abs(scaled.EffectiveTimeScale - 0.125f) < 1e-4f
                    && Math.Abs(scaled.EffectivePlaybackRate - 0.25f) < 1e-4f
                    && Math.Abs(scaled.PositionSeconds - 1.25) <= 0.02;

                // 时间缩放=0（冻结）：视频位置不变、有效速率=0（音频应暂停而非继续以原速播放）。
                scaleNode.TimeScale = 0f;
                tree.Update(new GameTime(TimeSpan.FromSeconds(2.0), TimeSpan.FromSeconds(0.5)), 1.0f);
                bool freezeOk = scaled.EffectiveTimeScale == 0f && scaled.EffectivePlaybackRate == 0f
                    && Math.Abs(scaled.PositionSeconds - 1.25) <= 0.02;
                tree.Clear();
                check(startOk && halfOk && speedOk && sceneBaseOk && freezeOk,
                    "VIDEO40 NodeTree 时间缩放传播：节点 0.5×、PlaybackSpeed 合成、场景基因子 0.25×、冻结 0× 下视频时钟与 EffectivePlaybackRate 一致",
                    $"start={startOk} half={halfOk} speed={speedOk} base={sceneBaseOk} freeze={freezeOk} scale={scaled.EffectiveTimeScale:F3} rate={scaled.EffectivePlaybackRate:F3} pos={scaled.PositionSeconds:F3}");

                // 层级模式：父 0.5× Multiply → 子 0.5× = 0.25×；父改 SelfOnly/Absolute 后子回到 1×（与 NodeTree GameTime 一致）。
                var tree2 = new NodeTree();
                var parent = tree2.CreateNode("ScaleParent");
                parent.TimeScale = 0.5f;
                var child = new Node("ScaleChild");
                parent.AddChild(child);
                child.TimeScale = 0.5f;
                var layered = child.AddComponent<MediaPlayer>();
                layered.PlayOnStart = false;
                layered.Enabled = true;
                layered.LoadClip(scaleClip);
                layered.Play();
                tree2.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(0.5)), 1.0f);
                bool multiplyOk = Math.Abs(layered.EffectiveTimeScale - 0.25f) < 1e-4f
                    && Math.Abs(layered.PositionSeconds - 0.125) <= 0.02;

                child.TimeScale = 1f; // 隔离父节点模式：子自身不再缩放，只观察父 SelfOnly/Absolute 对子的因子
                parent.TimeScaleMode = TimeScaleMode.SelfOnly;
                tree2.Update(new GameTime(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(0.25)), 1.0f);
                bool selfOnlyOk = Math.Abs(layered.EffectiveTimeScale - 1.0f) < 1e-4f
                    && Math.Abs(layered.PositionSeconds - 0.375) <= 0.02;

                parent.TimeScaleMode = TimeScaleMode.Absolute;
                tree2.Update(new GameTime(TimeSpan.FromSeconds(0.75), TimeSpan.FromSeconds(0.25)), 1.0f);
                bool absoluteOk = Math.Abs(layered.EffectiveTimeScale - 1.0f) < 1e-4f
                    && Math.Abs(layered.PositionSeconds - 0.625) <= 0.02;
                tree2.Clear();
                check(multiplyOk && selfOnlyOk && absoluteOk,
                    "VIDEO41 时间缩放模式与视频推进一致：父子 Multiply 0.25×；父 SelfOnly/Absolute 时子节点 1×（ITimeScaleAware 因子同口径）",
                    $"multiply={multiplyOk} selfOnly={selfOnlyOk} absolute={absoluteOk} scale={layered.EffectiveTimeScale:F3} pos={layered.PositionSeconds:F3}");
            }
            catch (Exception ex) { check(false, "VIDEO40-41 NodeTree 时间缩放异常", ex.ToString()); }

            // 节点自身禁用/启用：播放器随节点暂停/续播，不重载剪辑、不重复创建音频输出（防多次切换叠加声音）。
            try
            {
                using var lifeClip = VideoClip.Open(Path.Combine(fixtures, "sample_h264_aac.mp4"));
                var lifeNode = new Node("MediaNodeLifecycleProbe");
                lifeNode.Enabled = true;
                var life = lifeNode.AddComponent<MediaPlayer>();
                life.PlayOnStart = false;
                life.Enabled = true;
                life.LoadClip(lifeClip);
                life.Play();
                life.Advance(TimeSpan.FromSeconds(0.4));
                double atDisable = life.PositionSeconds;
                var boundClip = life.Clip;
                long framesAtDisable = life.PresentedFrameCount;

                lifeNode.Enabled = false;
                bool disableStops = life.IsPaused && !life.IsPlaying && !life.IsAudioPlaying
                    && Math.Abs(life.PositionSeconds - atDisable) < 1e-6;
                life.Advance(TimeSpan.FromSeconds(0.5));
                bool pausedNoAdvance = life.IsPaused && Math.Abs(life.PositionSeconds - atDisable) < 1e-6;

                lifeNode.Enabled = true;
                bool enableResumes = life.IsPlaying && ReferenceEquals(life.Clip, boundClip)
                    && Math.Abs(life.PositionSeconds - atDisable) < 1e-6
                    && life.PresentedFrameCount == framesAtDisable;

                // 连续多次禁用/启用：每次都只是暂停→续播；剪辑引用/已呈现帧数/位置都不重置（没有重新装载）。
                bool cyclesOk = true;
                for (int i = 0; i < 4; i++)
                {
                    lifeNode.Enabled = false;
                    bool d = life.IsPaused && ReferenceEquals(life.Clip, boundClip)
                        && Math.Abs(life.PositionSeconds - atDisable) < 1e-6
                        && life.PresentedFrameCount == framesAtDisable;
                    lifeNode.Enabled = true;
                    bool e = life.IsPlaying && ReferenceEquals(life.Clip, boundClip)
                        && life.PresentedFrameCount == framesAtDisable;
                    if (!(d && e)) cyclesOk = false;
                }
                life.Advance(TimeSpan.FromSeconds(0.25));
                bool continues = life.IsPlaying && ReferenceEquals(life.Clip, boundClip)
                    && Math.Abs(life.PositionSeconds - (atDisable + 0.25)) <= 0.02;
                check(disableStops && pausedNoAdvance && enableResumes && cyclesOk && continues,
                    "VIDEO42 节点禁用→媒体暂停（时钟不推进）；启用→从原位置续播、不重载剪辑；连续 4 次切换无重复装载/重置",
                    $"disable={disableStops} paused={pausedNoAdvance} resume={enableResumes} cycles={cyclesOk} continue={continues} pos={life.PositionSeconds:F3} frames={life.PresentedFrameCount}");
                lifeNode.RemoveComponent<MediaPlayer>();
            }
            catch (Exception ex) { check(false, "VIDEO42 节点禁用/启用媒体生命周期异常", ex.ToString()); }

            // 初始禁用节点 + PlayOnStart：装载后不偷跑音频；首次启用节点时才自动播放一次。
            try
            {
                using var autoClip = VideoClip.Open(Path.Combine(fixtures, "sample_h264_aac.mp4"));
                var autoNode = new Node("DisabledAutoStartProbe");
                autoNode.Enabled = false;
                var auto = autoNode.AddComponent<MediaPlayer>();
                auto.PlayOnStart = true;
                auto.Enabled = true;
                auto.LoadClip(autoClip);
                bool heldWhileDisabled = auto.PlaybackState == VideoPlaybackState.Stopped
                    && !auto.IsPlaying && auto.HasPresentedFrame;
                autoNode.Enabled = true;
                bool startsOnEnable = auto.IsPlaying && auto.PlaybackState == VideoPlaybackState.Playing;
                autoNode.Enabled = false;
                bool pausedAgain = auto.IsPaused && !auto.IsAudioPlaying;
                autoNode.Enabled = true;
                bool resumesAgain = auto.IsPlaying && auto.PlaybackState == VideoPlaybackState.Playing;
                check(heldWhileDisabled && startsOnEnable && pausedAgain && resumesAgain,
                    "VIDEO43 初始禁用节点上的 PlayOnStart 媒体不偷跑；节点首次启用时自动播放，后续禁用/启用暂停/续播",
                    $"held={heldWhileDisabled} start={startsOnEnable} paused={pausedAgain} resume={resumesAgain} state={auto.PlaybackState}");
                autoNode.RemoveComponent<MediaPlayer>();
            }
            catch (Exception ex) { check(false, "VIDEO43 初始禁用节点自动播放异常", ex.ToString()); }
        }

        private static (int Frames, int Crossings, byte[] FirstChunk) ReadResampled(
            byte[] pcm, double rate, int crossingFrameLimit)
        {
            var reader = new PcmResamplingReader(pcm, 0.0, rate);
            int frames = 0;
            int crossings = 0;
            int counted = 0;
            short previous = 0;
            byte[]? firstChunk = null;
            while (true)
            {
                byte[]? chunk = reader.ReadChunk(4800);
                if (chunk == null) break;
                firstChunk ??= chunk;
                frames += chunk.Length / FFmpegAudioDecoder.BytesPerFrame;
                for (int i = 0; i + 3 < chunk.Length && counted < crossingFrameLimit; i += 4)
                {
                    short sample = (short)(chunk[i] | (chunk[i + 1] << 8));
                    if (counted > 0 && ((previous < 0 && sample >= 0) || (previous >= 0 && sample < 0)))
                        crossings++;
                    previous = sample;
                    counted++;
                }
            }
            return (frames, crossings, firstChunk ?? Array.Empty<byte>());
        }
    }
}
