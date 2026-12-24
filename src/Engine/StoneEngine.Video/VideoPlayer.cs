using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using StoneEngine.SceneAssets;

namespace StoneEngine.Video
{
    /// <summary>视频播放器的播放状态。</summary>
    public enum VideoPlaybackState
    {
        /// <summary>已装载并停在首帧（或未装载）。</summary>
        Stopped,
        /// <summary>正在按播放时钟推进。</summary>
        Playing,
        /// <summary>已暂停并保留当前帧/进度。</summary>
        Paused,
        /// <summary>非循环播放已到片尾。</summary>
        Ended,
    }

    /// <summary>帧上传事件参数。</summary>
    public sealed class VideoFramePresentedEventArgs : EventArgs
    {
        /// <summary>本帧在剪辑时间轴上的显示时间。</summary>
        public TimeSpan Timestamp { get; }

        /// <summary>递增的已呈现帧序号（从 1 开始）。</summary>
        public long FrameIndex { get; }

        /// <summary>当前帧纹理；在无 GraphicsDevice 的无头测试环境可为 null。</summary>
        public Texture2D? Texture { get; }

        /// <summary>创建事件参数。</summary>
        public VideoFramePresentedEventArgs(TimeSpan timestamp, long frameIndex, Texture2D? texture)
        {
            Timestamp = timestamp;
            FrameIndex = frameIndex;
            Texture = texture;
        }
    }

    /// <summary>
    /// 视频播放器抽象基类（统一可添加入口为 <see cref="MediaPlayer"/>）：继承 <see cref="Sprite"/>，因此天然是一个可被 <see cref="SpriteRenderer"/> 绘制的
    /// 渲染对象，并完整复用 Sprite 的图层/排序/位置/尺寸/锚点/颜色、<see cref="Sprite.Texture"/> 与
    /// <see cref="Sprite.Material"/>（<c>Tex2DMaterial</c>：自定义 <c>Shader</c>/Effect、纹理槽、参数）。
    /// <para>
    /// 解码器每次呈现新帧时把 RGBA 像素上传到组件持有的同一张 <see cref="Texture2D"/> 中。
    /// <see cref="CurrentFrameTexture"/>（即 <see cref="Sprite.Texture"/>）可直接传给任意 SpriteBatch/Effect
    /// 纹理参数，与普通纹理没有区别；在编辑器中也可在 Sprite 的「材质/着色器」栏绑定自定义着色器，
    /// 着色器按 MonoGame 约定采样 <c>MainTex</c>/<c>Texture</c>/<c>SpriteTexture</c> 即可拿到当前帧。
    /// </para>
    /// <para>
    /// 播放时间由引擎节点更新链驱动（实现 <see cref="IUpdatableSettings"/> + 内部 <c>IUpdatableDriver</c>），
    /// 使用 <see cref="GameTime.ElapsedGameTime"/>，因此自动遵循场景/节点时间缩放与组件启用状态。
    /// 容器含音频轨时同时解码为 48 kHz 立体声 16-bit PCM，并通过 <see cref="DynamicSoundEffectInstance"/>
    /// 与视频时钟一起播放/暂停/停止/跳转/循环；音频输出不可用或无音频轨时自动静音降级，不影响视频呈现。
    /// </para>
    /// <para>
    /// 本类为 <c>abstract</c> 且没有 <c>[UniqueComponent]</c>，不会出现在编辑器「添加组件」菜单中，
    /// 也不能通过 <c>node.AddComponent&lt;VideoPlayer&gt;()</c> 直接创建；请在节点上添加 <see cref="MediaPlayer"/>。
    /// </para>
    /// </summary>
    public abstract class VideoPlayer : Sprite, IUpdatableSettings, IUpdatableDriver, ITimeScaleAware
    {
        private const double TimestampEpsilon = 0.0005;
        protected const int AudioChunkFrames = FFmpegAudioDecoder.OutputSampleRate / 10; // 100 ms 输出帧
        protected const int AudioChunkBytes = AudioChunkFrames * FFmpegAudioDecoder.BytesPerFrame;
        protected const int AudioBytesPerSecond = FFmpegAudioDecoder.OutputSampleRate
            * FFmpegAudioDecoder.BytesPerFrame;

        private string? _clipName;
        private bool _playOnStart = true;
        private bool _loop;
        private float _playbackSpeed = 1f;
        private int _updateOrder;

        private VideoClip? _clip;
        private IVideoDecoder? _decoder;
        private Texture2D? _frameTexture;
        private VideoPlaybackState _state = VideoPlaybackState.Stopped;
        private double _positionSeconds;
        private bool _disposed;

        private IResourceManager? _boundResourceManager;
        private string? _boundResourceName;

        private bool _pendingAutoStart;
        private bool _autoStartApplied;
        private bool _hasPresentedFrame;
        private long _presentedFrameIndex;
        private TimeSpan _lastFrameTimestamp;
        private int _frameWidth;
        private int _frameHeight;
        private ComponentCollection? _hookedComponents;
        private Node? _hookedOwnerNode;
        private bool _pausedByNodeDisable;

        private byte[]? _audioPcm;
        private PcmResamplingReader? _audioReader;
        private DynamicSoundEffectInstance? _audioInstance;
        private bool _audioUnavailable;
        private bool _audioBufferStartLogged;
        private float _volume = 1f;
        private float _effectiveTimeScale = 1f;

        /// <summary>构造播放器：默认线性采样（视频缩放更平滑，可由 Sprite.TextureFilter 覆盖）。</summary>
        protected VideoPlayer()
        {
            PlayOnStart = true;
            Loop = false;
            PlaybackSpeed = 1f;
            Volume = 1f;
            TextureFilter = SpriteTextureFilter.Linear;
        }

        /// <summary>
        /// 视频资产名（对应资源管理器中的 <see cref="VideoClip"/>，如 <c>Assets/intro</c>）。
        /// 场景装配后由 <see cref="SceneVideoBinder"/> 装载；运行时修改本属性且组件已在场景中时
        /// 会立即尝试重新按名装载。
        /// </summary>
        [SceneProperty(Category = "Video", Label = "视频", Order = 0, AssetType = ScenePropertyAssetType.Video)]
        public string? ClipName
        {
            get => _clipName;
            set
            {
                string? normalized = string.IsNullOrWhiteSpace(value) ? null : value;
                if (string.Equals(_clipName, normalized, StringComparison.Ordinal)) return;
                _clipName = normalized;

                if (normalized == null)
                {
                    // 资源管理器绑定的资产被清空时同步卸载；手动 LoadClip 的剪辑不受 ClipName 影响。
                    if (_boundResourceManager != null) UnloadClip();
                    return;
                }

                // 场景构建阶段 OwnerScene 尚不可用：留给 SceneVideoBinder 统一绑定。
                if (MountNode?.OwnerScene != null)
                {
                    var rm = MountNode.OwnerScene.Game.GetService<IResourceManager>();
                    if (rm != null) SceneVideoBinder.BindOne(rm, this);
                }
            }
        }

        /// <summary>装载后是否在组件首次启用时自动播放。</summary>
        [SceneProperty(Category = "Video", Label = "自动播放", Order = 1)]
        public bool PlayOnStart
        {
            get => _playOnStart;
            set => _playOnStart = value;
        }

        /// <summary>是否循环播放。</summary>
        [SceneProperty(Category = "Video", Label = "循环", Order = 2)]
        public bool Loop
        {
            get => _loop;
            set => _loop = value;
        }

        /// <summary>播放速度倍率（0 表示原地暂停推进；范围 0–8）。</summary>
        [SceneProperty(Category = "Video", Label = "播放速度", Order = 3, Min = 0, Max = 8, Step = 0.1)]
        public float PlaybackSpeed
        {
            get => _playbackSpeed;
            set
            {
                float clamped = ClampSpeed(value);
                if (_playbackSpeed.Equals(clamped)) return;
                _playbackSpeed = clamped;
                ApplyAudioPlaybackRate();
            }
        }

        /// <summary>音频输出音量 [0, 1]（0 为静音；不影响视频画面）。</summary>
        [SceneProperty(Category = "Audio", Label = "音量", Order = 5, Min = 0, Max = 1, Step = 0.05)]
        public float Volume
        {
            get => _volume;
            set
            {
                float clamped = float.IsNaN(value) ? 0f : Math.Clamp(value, 0f, 1f);
                _volume = clamped;
                OnVolumeChanged(clamped);
            }
        }

        /// <summary>逐帧更新顺序（越小越先更新）。</summary>
        [SceneProperty(Category = "Video", Label = "更新顺序", Order = 4)]
        public int UpdateOrder
        {
            get => _updateOrder;
            set
            {
                if (_updateOrder == value) return;
                _updateOrder = value;
                UpdateOrderChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 引擎更新链（<see cref="ITimeScaleAware"/>）最近通知的累计有效时间缩放：
        /// 场景/子场景 TimeScale × 从根到本节点的节点 TimeScale 累计（1=实时，0=冻结）。
        /// 视频时钟直接使用 NodeTree 按该因子缩放后的 GameTime；音频设备则据此重采样以保持声画同步。
        /// </summary>
        public float EffectiveTimeScale => _effectiveTimeScale;

        /// <summary>播放时钟实际速率 = PlaybackSpeed × EffectiveTimeScale；音频重采样与视频推进共用该口径。</summary>
        public float EffectivePlaybackRate => _playbackSpeed * _effectiveTimeScale;

        /// <summary>更新顺序变化事件（与 <see cref="IUpdatableSettings"/> 排序链配合）。</summary>
        public event EventHandler<EventArgs>? UpdateOrderChanged;

        /// <summary>当前播放状态。</summary>
        public VideoPlaybackState PlaybackState => _state;

        /// <summary>是否正在播放。</summary>
        public bool IsPlaying => _state == VideoPlaybackState.Playing;

        /// <summary>是否已暂停。</summary>
        public bool IsPaused => _state == VideoPlaybackState.Paused;

        /// <summary>是否已播到结尾（非循环模式）。</summary>
        public bool HasEnded => _state == VideoPlaybackState.Ended;

        /// <summary>当前已装载的剪辑（不拥有剪辑生命周期；资源管理器绑定时按引用计数释放）。</summary>
        public VideoClip? Clip => _clip;

        /// <summary>当前剪辑元数据；未装载时为 null。</summary>
        public VideoInfo? Info => _clip?.Info;

        /// <summary>
        /// 当前帧纹理（等同于继承的 <see cref="Sprite.Texture"/>）。帧更新时原地写入同一张纹理
        /// （尺寸不变时对象引用不变），可直接作为普通纹理交给着色器/材质/其他渲染对象。
        /// 未解码出首帧或无 GraphicsDevice 时为 null。
        /// </summary>
        public Texture2D? CurrentFrameTexture => _frameTexture;

        /// <summary>当前纹理的宽高（未创建纹理时为 0）。</summary>
        public int FrameWidth => _frameWidth;
        /// <summary>当前纹理的高（未创建纹理时为 0）。</summary>
        public int FrameHeight => _frameHeight;

        /// <summary>是否已经呈现过至少一帧。</summary>
        public bool HasPresentedFrame => _hasPresentedFrame;

        /// <summary>已呈现帧的递增计数（重复 Seek 到同一帧也会计入）。</summary>
        public long PresentedFrameCount => _presentedFrameIndex;

        /// <summary>最近一次呈现帧在剪辑时间轴上的时间。</summary>
        public TimeSpan LastFrameTimestamp => _lastFrameTimestamp;

        /// <summary>当前播放时钟（剪辑时间轴上的位置）。</summary>
        public TimeSpan Position => TimeSpan.FromSeconds(_positionSeconds);

        /// <summary>当前播放时钟（秒）。</summary>
        public double PositionSeconds => _positionSeconds;

        /// <summary>剪辑片长（秒）；未装载或未知时为 0。</summary>
        public double DurationSeconds => _clip?.Info.Duration.TotalSeconds ?? 0.0;

        /// <summary>是否已成功解码出可供播放的音频 PCM（容器有音轨但解码失败时为 false）。</summary>
        public bool HasPlayableAudio => _audioPcm != null && _audioPcm.Length >= FFmpegAudioDecoder.BytesPerFrame;

        /// <summary>已解码音频的时长（48 kHz 立体声 16-bit）；无音频时为 0。</summary>
        public TimeSpan AudioDuration => TimeSpan.FromSeconds((_audioPcm?.Length ?? 0) / (double)AudioBytesPerSecond);

        /// <summary>当前播放器已解码的共享 PCM 缓冲（测试/诊断用；只读，不应修改）。</summary>
        internal byte[]? DecodedAudioPcm => _audioPcm;

        /// <summary>内建（直连 DynamicSoundEffectInstance）音频输出是否正在播放。</summary>
        protected bool IsDirectAudioPlaying => _audioInstance?.State == SoundState.Playing;

        /// <summary>资源管理器绑定后的资产名；手动 <see cref="LoadClip"/> 时为 null。</summary>
        public string? LoadedResourceName => _boundResourceName;

        internal bool IsBoundTo(IResourceManager rm, string assetName)
            => ReferenceEquals(_boundResourceManager, rm)
               && string.Equals(_boundResourceName, assetName, StringComparison.Ordinal)
               && _clip != null
               && _decoder != null;

        /// <summary>每次有一帧写入纹理（或因无图形设备而仅被解码呈现）时触发。</summary>
        public event EventHandler<VideoFramePresentedEventArgs>? FramePresented;

        // ==================== 生命周期 ====================

        /// <inheritdoc/>
        public override void Mount(Node node)
        {
            UnhookOwnerComponents();
            base.Mount(node);
            if (MountNode != null)
            {
                // Node.RemoveComponent/Components.Clear 不保证调用组件 Disposing；播放器自行监听
                // 所属节点组件集合的移除事件，在组件被移除/节点释放时归还解码器/纹理/资源引用。
                _hookedComponents = MountNode.Components;
                _hookedComponents.Removed += OnOwnerComponentsRemoved;
                // 节点禁用不经过组件 OnDisable（NodeTree 直接跳过整棵禁用节点）：播放器自行监听所属节点启用状态，
                // 禁用时暂停音频/时钟，重新启用时按暂停前状态恢复，避免音频继续播放或重复起播/叠加声道。
                _hookedOwnerNode = MountNode;
                _hookedOwnerNode.EnabledChanged += OnOwnerNodeEnabledChanged;
            }
        }

        private void UnhookOwnerComponents()
        {
            if (_hookedComponents == null) return;
            _hookedComponents.Removed -= OnOwnerComponentsRemoved;
            _hookedComponents = null;
            if (_hookedOwnerNode != null)
            {
                _hookedOwnerNode.EnabledChanged -= OnOwnerNodeEnabledChanged;
                _hookedOwnerNode = null;
            }
        }

        private void OnOwnerComponentsRemoved(object? sender, ComponentCollectionEventArgs e)
        {
            if (!ReferenceEquals(e.Component, this)) return;
            UnhookOwnerComponents();
            ReleasePlaybackResources();
            ReleaseResourceBinding();
            _clip = null;
            _state = VideoPlaybackState.Stopped;
            _positionSeconds = 0.0;
            _pendingAutoStart = false;
            _autoStartApplied = false;
            _pausedByNodeDisable = false;
        }

        /// <summary>
        /// 所属节点 Enabled 变化：节点被禁用时暂停正在播放的媒体（视频不再更新、音频必须停止输出）；
        /// 重新启用时从暂停位置继续，不重新装载剪辑/不创建第二个音频输出。
        /// 场景中的节点若初始为禁用且 PlayOnStart=true，则等到首次启用时再自动播放。
        /// </summary>
        private void OnOwnerNodeEnabledChanged(object? sender, EventArgs e)
        {
            if (_disposed) return;
            var node = _hookedOwnerNode;
            if (node == null || !ReferenceEquals(node, MountNode)) return;

            if (!node.Enabled)
            {
                if (_state == VideoPlaybackState.Playing)
                {
                    _pausedByNodeDisable = true;
                    Pause();
                }
                return;
            }

            if (!IsOwnerNodeEnabledInHierarchy()) return;
            if (_pausedByNodeDisable)
            {
                // 组件当前被禁用时保留“节点禁用前在播放”的标记，等组件重新启用时再续播。
                if (_state == VideoPlaybackState.Paused && Enabled)
                {
                    _pausedByNodeDisable = false;
                    Play();
                }
                return;
            }
            if (_playOnStart && !_autoStartApplied && Enabled && _decoder != null)
            {
                _autoStartApplied = true;
                _pendingAutoStart = false;
                Play();
            }
        }

        /// <summary>
        /// 节点本身以及整条父链都 Enabled 才算可播放。禁用的祖先节点同样会让 NodeTree 跳过本节点更新/渲染；
        /// 无场景的独立节点（无头测试/手动驱动）也遵循 Node.Enabled（默认新建节点在显式启用前为 false）。
        /// </summary>
        private bool IsOwnerNodeEnabledInHierarchy()
        {
            var node = MountNode;
            if (node == null) return true;
            for (var current = node; current != null; current = current.Parent)
            {
                if (!current.Enabled) return false;
            }
            return true;
        }

        /// <inheritdoc/>
        protected override void OnEnable()
        {
            base.OnEnable();
            if (_pausedByNodeDisable)
            {
                if (_state == VideoPlaybackState.Paused && IsOwnerNodeEnabledInHierarchy())
                {
                    _pausedByNodeDisable = false;
                    Play();
                }
                return;
            }
            if (_playOnStart && !_autoStartApplied)
            {
                if (!IsOwnerNodeEnabledInHierarchy())
                {
                    _pendingAutoStart = true;
                }
                else if (_decoder != null)
                {
                    _autoStartApplied = true;
                    Play();
                }
                else
                {
                    _pendingAutoStart = true;
                }
            }
        }

        /// <inheritdoc/>
        protected override void OnDisable()
        {
            base.OnDisable();
            if (_state == VideoPlaybackState.Playing) Pause();
        }

        /// <inheritdoc/>
        protected override void UnloadContentCore()
        {
            ReleasePlaybackResources();
            ReleaseResourceBinding();
            _clip = null;
            _state = VideoPlaybackState.Stopped;
            _positionSeconds = 0.0;
            _pendingAutoStart = false;
            _autoStartApplied = false;
            _pausedByNodeDisable = false;
            base.UnloadContentCore();
        }

        /// <inheritdoc/>
        protected override void Disposing(bool isDisposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                UnhookOwnerComponents();
                ReleasePlaybackResources();
                _clip = null;
                ReleaseResourceBinding();
                _state = VideoPlaybackState.Stopped;
                _pausedByNodeDisable = false;
            }
            base.Disposing(isDisposing);
        }

        /// <inheritdoc/>
        public override void OnReturnedToPool()
        {
            UnhookOwnerComponents();
            ReleasePlaybackResources();
            ReleaseResourceBinding();
            _clip = null;
            _state = VideoPlaybackState.Stopped;
            _positionSeconds = 0.0;
            _autoStartApplied = false;
            _pendingAutoStart = false;
            _pausedByNodeDisable = false;
            base.OnReturnedToPool();
        }

        // ==================== 装载 ====================

        /// <summary>
        /// 手动装载剪辑（调用方拥有 <paramref name="clip"/> 的生命周期；播放器只创建自己的解码器/帧纹理）。
        /// 装载后停在首帧，不自动播放；资源管理器绑定会解除。
        /// </summary>
        public void LoadClip(VideoClip clip)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            ThrowIfDisposed();
            ReleaseResourceBinding();
            ReleasePlaybackResources();
            try
            {
                SetClipInternal(clip);
            }
            catch
            {
                ReleasePlaybackResources();
                _clip = null;
                _state = VideoPlaybackState.Stopped;
                throw;
            }
        }

        /// <summary>卸载当前剪辑、解码器与帧纹理，回到未装载状态。</summary>
        public void UnloadClip()
        {
            ReleasePlaybackResources();
            ReleaseResourceBinding();
            _clip = null;
            _positionSeconds = 0.0;
            _state = VideoPlaybackState.Stopped;
            _pendingAutoStart = false;
            _autoStartApplied = false;
            _pausedByNodeDisable = false;
        }

        /// <summary>场景绑定器入口：从资源管理器装载视频并接管一次引用计数。</summary>
        internal void BindClipFromResource(IResourceManager rm, string assetName, VideoClip clip)
        {
            if (rm == null) throw new ArgumentNullException(nameof(rm));
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            ThrowIfDisposed();

            if (ReferenceEquals(_boundResourceManager, rm)
                && string.Equals(_boundResourceName, assetName, StringComparison.Ordinal)
                && ReferenceEquals(_clip, clip)
                && _decoder != null)
                return;

            ReleaseResourceBinding();
            ReleasePlaybackResources();

            _boundResourceManager = rm;
            _boundResourceName = assetName;
            try
            {
                SetClipInternal(clip);
            }
            catch
            {
                ReleasePlaybackResources();
                _clip = null;
                _boundResourceManager = null;
                _boundResourceName = null;
                rm.Release(assetName);
                _state = VideoPlaybackState.Stopped;
                throw;
            }

            if (PlayOnStart && !_autoStartApplied && Enabled && IsOwnerNodeEnabledInHierarchy())
            {
                _autoStartApplied = true;
                _pendingAutoStart = false;
                Play();
            }
        }

        private void SetClipInternal(VideoClip clip)
        {
            _clip = clip;
            _positionSeconds = 0.0;
            _state = VideoPlaybackState.Stopped;
            _hasPresentedFrame = false;
            _autoStartApplied = false;
            _audioPcm = clip.GetOrDecodeAudioPcm();
            _audioReader = null;

            _decoder = clip.CreateDecoder();
            if (!_decoder.Seek(TimeSpan.Zero, out VideoFrame first))
                throw new InvalidOperationException($"视频《{clip.Name}》没有可解码的视频帧。");
            PresentFrame(first);

            if (_pendingAutoStart)
            {
                if (PlayOnStart && Enabled && IsOwnerNodeEnabledInHierarchy())
                {
                    _pendingAutoStart = false;
                    _autoStartApplied = true;
                    Play();
                }
            }
        }

        // ==================== 播放控制 ====================

        /// <summary>开始/继续播放；已在片尾时从头重播。未装载剪辑时，若设置了 ClipName 会尝试按名装载。</summary>
        [SceneMethod(Label = "播放", Order = 10, Description = "开始或继续播放；非循环模式下已到片尾时从头播放。")]
        public void Play()
        {
            ThrowIfDisposed();
            if (_clip == null || _decoder == null)
            {
                if (!string.IsNullOrWhiteSpace(ClipName) && MountNode?.OwnerScene?.Game != null)
                {
                    var rm = MountNode.OwnerScene.Game.GetService<IResourceManager>();
                    if (rm != null) SceneVideoBinder.BindOne(rm, this);
                }
                if (_clip == null || _decoder == null)
                {
                    DebugLog.Warn("[VideoPlayer] Play 失败：尚未装载视频（ClipName 为空或资产装载失败）。");
                    return;
                }
            }

            if (_state == VideoPlaybackState.Ended)
            {
                if (!SeekInternal(0.0)) return;
                _positionSeconds = 0.0;
            }
            _state = VideoPlaybackState.Playing;
            StartAudioAt(_positionSeconds);
        }

        /// <summary>暂停并保留当前帧与进度。</summary>
        [SceneMethod(Label = "暂停", Order = 20, Description = "暂停在当前帧与当前进度。")]
        public void Pause()
        {
            if (_state != VideoPlaybackState.Playing) return;
            PauseAudio();
            _state = VideoPlaybackState.Paused;
        }

        /// <summary>停止并回到首帧（状态回到 Stopped）。</summary>
        [SceneMethod(Label = "停止", Order = 30, Description = "停止播放并回到首帧。")]
        public void Stop()
        {
            ThrowIfDisposed();
            if (_clip == null || _decoder == null)
            {
                StopAudio();
                _state = VideoPlaybackState.Stopped;
                _positionSeconds = 0.0;
                return;
            }
            if (SeekInternal(0.0)) _positionSeconds = 0.0;
            StopAudio();
            _state = VideoPlaybackState.Stopped;
        }

        /// <summary>跳转到指定剪辑时间。播放中跳转后保持播放；片尾跳回中间帧时转为暂停。</summary>
        public void Seek(TimeSpan position)
        {
            ThrowIfDisposed();
            if (_clip == null || _decoder == null) return;

            double target = position.TotalSeconds;
            if (double.IsNaN(target) || target < 0.0) target = 0.0;
            double duration = DurationSeconds;
            if (duration > 0.0 && target > duration) target = duration;

            if (!SeekInternal(target)) return;
            _positionSeconds = target;
            if (_state == VideoPlaybackState.Ended && (duration <= 0.0 || target < duration - TimestampEpsilon))
                _state = VideoPlaybackState.Paused;
            if (_state == VideoPlaybackState.Playing) StartAudioAt(_positionSeconds);
            else StopAudio();
        }

        /// <summary>按秒跳转（便捷重载）。</summary>
        public void SeekSeconds(double seconds) => Seek(TimeSpan.FromSeconds(seconds));

        private bool SeekInternal(double targetSeconds)
        {
            if (_decoder == null) return false;
            if (!_decoder.Seek(TimeSpan.FromSeconds(targetSeconds), out VideoFrame frame))
                return false;
            PresentFrame(frame);
            return true;
        }

        // ==================== 每帧推进 ====================

        /// <summary>
        /// 内部逐帧驱动入口（仅引擎节点更新链调用）。脚本/业务逻辑请用播放控制 API 或订阅更新事件。
        /// </summary>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (_disposed) return;
            Advance(gameTime.ElapsedGameTime);
        }

        /// <summary>
        /// 节点更新链在本帧驱动前通知累计有效时间缩放。视频时钟由 NodeTree 缩放后的 GameTime 驱动，
        /// 音频设备独立于 GameTime 运行，因此这里在因子变化时重设音频播放速率（重采样）。
        /// </summary>
        void ITimeScaleAware.OnEffectiveTimeScale(float effectiveTimeScale)
        {
            if (float.IsNaN(effectiveTimeScale) || effectiveTimeScale < 0f) effectiveTimeScale = 0f;
            if (Math.Abs(_effectiveTimeScale - effectiveTimeScale) < 1e-5f) return;
            _effectiveTimeScale = effectiveTimeScale;
            if (_disposed) return;
            ApplyAudioPlaybackRate();
        }

        /// <summary>
        /// 按经过的时间手动推进播放时钟。正常运行时由引擎更新链自动调用；
        /// 在无窗口测试/自定义时钟（如回放系统）中可直接调用。非播放状态调用无效果。
        /// </summary>
        /// <param name="elapsed">
        /// 经过的时间。引擎更新链传入的 GameTime 已由 Scene/NodeTree 应用完整时间缩放；
        /// 方法内部再乘 PlaybackSpeed。手动调用方若模拟时间缩放，应传入已缩放的 elapsed。
        /// </param>
        public virtual void Advance(TimeSpan elapsed)
        {
            if (_state != VideoPlaybackState.Playing || _clip == null || _decoder == null) return;

            double dt = elapsed.TotalSeconds * _playbackSpeed;
            if (!double.IsFinite(dt) || dt <= 0.0) return;

            double duration = _clip.Info.Duration.TotalSeconds;
            double nextPosition = _positionSeconds + dt;

            if (duration > 0.0 && nextPosition >= duration)
            {
                if (!Loop)
                {
                    ConsumeFramesUpTo(duration + TimestampEpsilon);
                    _positionSeconds = duration;
                    StopAudio();
                    _state = VideoPlaybackState.Ended;
                    return;
                }

                // 循环：按片长取模后定位到新位置；单次 Advance 跨过多个循环也只保留当前落点。
                nextPosition %= duration;
                if (nextPosition < 0.0) nextPosition += duration;
                _positionSeconds = nextPosition;
                if (!SeekInternal(_positionSeconds))
                {
                    StopAudio();
                    _state = VideoPlaybackState.Ended;
                    return;
                }
                StartAudioAt(_positionSeconds);
                if (nextPosition <= TimestampEpsilon) return; // 恰好回到片头：Seek 已呈现首帧。
                ConsumeFramesUpTo(_positionSeconds);
                return;
            }

            _positionSeconds = nextPosition;
            bool hasNext = ConsumeFramesUpTo(_positionSeconds);

            // 容器没写片长（duration == 0）时，以“解码器无后续帧”为片尾信号。
            if (!hasNext && duration <= 0.0)
            {
                if (Loop)
                {
                    _positionSeconds = 0.0;
                    if (!SeekInternal(0.0))
                    {
                        StopAudio();
                        _state = VideoPlaybackState.Ended;
                    }
                    else
                    {
                        StartAudioAt(0.0);
                    }
                }
                else
                {
                    StopAudio();
                    _state = VideoPlaybackState.Ended;
                }
            }
        }

        /// <summary>
        /// 顺序消费所有时间戳不晚于 <paramref name="positionSeconds"/> 的预读帧并上传纹理。
        /// 返回是否还存在下一帧（false 表示已到解码结尾）。
        /// </summary>
        private bool ConsumeFramesUpTo(double positionSeconds)
        {
            if (_decoder == null) return false;
            while (_decoder.TryPeekNextFrameTimestamp(out TimeSpan next))
            {
                if (next.TotalSeconds > positionSeconds + TimestampEpsilon) return true;
                if (!_decoder.TryReadNextFrame(out VideoFrame frame)) return false;
                PresentFrame(frame);
            }
            return false;
        }

        // ==================== 帧上传 ====================

        private void PresentFrame(VideoFrame frame)
        {
            EnsureFrameTexture(frame.Width, frame.Height);

            if (_frameTexture != null)
            {
                int byteCount = checked(frame.Width * frame.Height * 4);
                if (MemoryMarshal.TryGetArray(frame.Pixels, out ArraySegment<byte> segment)
                    && segment.Array != null && segment.Count >= byteCount)
                {
                    _frameTexture.SetData(0, null, segment.Array, segment.Offset, byteCount);
                }
                else
                {
                    byte[] copy = frame.Pixels.ToArray();
                    _frameTexture.SetData(0, null, copy, 0, byteCount);
                }
            }

            _hasPresentedFrame = true;
            _lastFrameTimestamp = frame.Timestamp;
            _presentedFrameIndex++;
            FramePresented?.Invoke(this,
                new VideoFramePresentedEventArgs(frame.Timestamp, _presentedFrameIndex, _frameTexture));
        }

        private void EnsureFrameTexture(int width, int height)
        {
            if (_frameTexture != null && !_frameTexture.IsDisposed
                && _frameTexture.Width == width && _frameTexture.Height == height)
                return;

            GraphicsDevice? device = MountNode?.OwnerScene?.Game?.GraphicsDevice ?? EngineGame.Graphics?.GraphicsDevice;

            // 无 GraphicsDevice（无头测试）：只更新解码状态，不创建 GPU 纹理。
            if (device == null || device.IsDisposed)
            {
                DisposeFrameTexture();
                _frameWidth = width;
                _frameHeight = height;
                return;
            }

            DisposeFrameTexture();
            SurfaceFormat format = RenderingSettings.Current.IsLinear
                ? SurfaceFormat.ColorSRgb
                : SurfaceFormat.Color;
            _frameTexture = new Texture2D(device, width, height, false, format)
            {
                Name = "VideoPlayer.Frame",
            };
            _frameWidth = width;
            _frameHeight = height;
            base.Texture = _frameTexture; // Sprite.Texture：仍可用于材质/着色器/外部直接绘制
        }

        private void DisposeFrameTexture()
        {
            if (_frameTexture == null) return;
            if (!ReferenceEquals(base.Texture, _frameTexture))
                _frameTexture.Dispose();
            else
            {
                // 先摘掉 Sprite 对它的引用，再释放；防止渲染器继续引用已释放纹理。
                base.Texture = null!;
                _frameTexture.Dispose();
            }
            _frameTexture = null;
            _frameWidth = 0;
            _frameHeight = 0;
        }

        // ==================== 音频输出 ====================

        /// <summary>音量变化钩子：默认更新内建音频实例；<see cref="MediaPlayer"/> 用它同步 AudioSystem 声道。</summary>
        protected virtual void OnVolumeChanged(float volume)
        {
            if (_audioInstance == null) return;
            try { _audioInstance.Volume = volume; } catch { /* 输出设备已丢失：下次重建 */ }
        }

        protected virtual void StartAudioAt(double positionSeconds)
        {
            if (_audioPcm == null || _audioPcm.Length < FFmpegAudioDecoder.BytesPerFrame) return;
            if (EffectivePlaybackRate <= 0f)
            {
                StopAudio();
                return;
            }

            var instance = EnsureAudioInstance();
            if (instance == null) return;

            try
            {
                instance.Stop(true);
                // 音频设备按真实时间消费输出；用重采样读取器把有效速率（PlaybackSpeed × 时间缩放）
                // 作用于源 PCM，使任意时间缩放下声音都与视频时钟一致（不再依赖 Pitch 的 0.5–2× 限制）。
                _audioReader = new PcmResamplingReader(_audioPcm, Math.Max(0.0, positionSeconds), EffectivePlaybackRate);
                instance.Volume = _volume;
                instance.Pitch = 0f;
                instance.Play();
                FillAudioBuffers(instance);
            }
            catch (Exception ex)
            {
                DisableAudio("播放失败", ex);
            }
        }

        protected virtual void PauseAudio()
        {
            if (_audioInstance == null) return;
            try
            {
                if (_audioInstance.State == SoundState.Playing) _audioInstance.Pause();
            }
            catch (Exception ex)
            {
                DisableAudio("暂停失败", ex);
            }
        }

        protected virtual void StopAudio()
        {
            _audioReader = null;
            if (_audioInstance == null) return;
            try
            {
                if (_audioInstance.State != SoundState.Stopped) _audioInstance.Stop(true);
            }
            catch (Exception ex)
            {
                DisableAudio("停止失败", ex);
            }
        }

        protected virtual void ApplyAudioPlaybackRate()
        {
            if (_state != VideoPlaybackState.Playing) return;
            if (_audioPcm == null || _audioPcm.Length < FFmpegAudioDecoder.BytesPerFrame) return;

            if (EffectivePlaybackRate <= 0f)
            {
                PauseAudio();
                return;
            }

            // 已排队的缓冲按旧速率生成，必须从当前视频位置按新速率重建队列，才能立即同步。
            StartAudioAt(_positionSeconds);
        }

        private DynamicSoundEffectInstance? EnsureAudioInstance()
        {
            if (_audioInstance != null) return _audioInstance;
            if (_audioUnavailable || _audioPcm == null) return null;

            // 无活跃图形设备 = 无头测试/未运行环境：不探测音频硬件，保持纯解码状态。
            GraphicsDevice? device = MountNode?.OwnerScene?.Game?.GraphicsDevice ?? EngineGame.Graphics?.GraphicsDevice;
            if (device == null || device.IsDisposed) return null;

            try
            {
                var instance = new DynamicSoundEffectInstance(
                    FFmpegAudioDecoder.OutputSampleRate, AudioChannels.Stereo);
                instance.Volume = _volume;
                instance.Pitch = 0f;
                instance.BufferNeeded += OnAudioBufferNeeded;
                _audioInstance = instance;
                DebugLog.Info($"[VideoPlayer] 音频输出已启用：{FFmpegAudioDecoder.OutputSampleRate} Hz 立体声 / 16-bit，时长 {AudioDuration.TotalSeconds:F2}s，有效速率={EffectivePlaybackRate:0.00}x");
                return instance;
            }
            catch (Exception ex)
            {
                _audioUnavailable = true;
                DebugLog.Warn($"[VideoPlayer] 无法创建音频输出（{ex.GetType().Name}: {ex.Message}），视频将静音播放。");
                return null;
            }
        }

        private void OnAudioBufferNeeded(object? sender, EventArgs e)
        {
            FillAudioBuffers(_audioInstance);
        }

        private void FillAudioBuffers(DynamicSoundEffectInstance? instance)
        {
            if (instance == null || !ReferenceEquals(instance, _audioInstance)) return;
            if (instance.State != SoundState.Playing) return;
            var reader = _audioReader;
            if (reader == null || !reader.HasMore) return;

            try
            {
                // 维持约 3 个 100ms 缓冲排队；BufferNeeded 在队列 ≤2 时触发。
                while (instance.PendingBufferCount < 3 && _audioReader != null && _audioReader.HasMore)
                {
                    byte[]? chunk = _audioReader.ReadChunk(AudioChunkFrames);
                    if (chunk == null || chunk.Length == 0) break;
                    instance.SubmitBuffer(chunk);
                    if (!_audioBufferStartLogged)
                    {
                        _audioBufferStartLogged = true;
                        DebugLog.Info($"[VideoPlayer] 音频缓冲已开始提交（{chunk.Length} 字节/块，状态={instance.State}，PCM 位置={_audioReader.SourceSeconds:F3}s，有效速率={_audioReader.PlaybackRate:0.00}x）。");
                    }
                }
            }
            catch (Exception ex)
            {
                DisableAudio("提交音频缓冲失败", ex);
            }
        }

        private void DisableAudio(string action, Exception ex)
        {
            _audioUnavailable = true;
            DisposeAudioInstance();
            DebugLog.Warn($"[VideoPlayer] 音频{action}（{ex.GetType().Name}: {ex.Message}），后续将静音播放。");
        }

        private void DisposeAudioInstance()
        {
            var instance = _audioInstance;
            _audioInstance = null;
            _audioReader = null;
            if (instance == null) return;
            try
            {
                instance.BufferNeeded -= OnAudioBufferNeeded;
                instance.Stop();
                instance.Dispose();
            }
            catch { /* 音频设备已关闭 */ }
        }

        protected virtual void ReleasePlaybackResources()
        {
            _decoder?.Dispose();
            _decoder = null;
            DisposeAudioInstance();
            _audioPcm = null;
            _audioReader = null;
            _audioUnavailable = false;
            _audioBufferStartLogged = false;
            DisposeFrameTexture();
        }

        private void ReleaseResourceBinding()
        {
            if (_boundResourceManager != null && _boundResourceName != null)
            {
                try { _boundResourceManager.Release(_boundResourceName); }
                catch { /* 资源管理器可能已先于场景释放 */ }
            }
            _boundResourceManager = null;
            _boundResourceName = null;
        }

        private static float ClampSpeed(float value)
        {
            if (float.IsNaN(value) || value < 0f) return 0f;
            return value > 8f ? 8f : value;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(VideoPlayer));
        }
    }
}
