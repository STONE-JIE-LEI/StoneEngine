using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using System;

namespace StoneEngine.Audio
{
    /// <summary>
    /// 音频发声组件，挂载到 Node 上用于播放音效。
    /// 支持 PlayOnStart 自动播放、循环播放、2D 空间音频（距离衰减 + 声像）。
    /// </summary>
    public class AudioSource : Component, IUpdatableSettings, IUpdatableDriver
    {
        private int _updateOrder;
        private SoundChannel _currentChannel;
        private bool _pendingPlayOnStart;

        /// <summary>
        /// 剪辑 URI 解析钩子（可选）：编辑器/宿主可把资产名映射到 Content 文件路径，
        /// 使 <see cref="Play"/> 在剪辑尚未注册时自动注册（支持 wav/mp3/ogg）。
        /// 未设置时保持旧行为：调用方必须先 <c>Audio.RegisterClip</c>。
        /// </summary>
        public static Func<string, string?>? ClipUriResolver { get; set; }

        /// <summary>
        /// 要播放的剪辑名称（需先通过 Audio.RegisterClip 注册）。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "剪辑", AssetType = ScenePropertyAssetType.Audio)]
        public string ClipName { get; set; }

        /// <summary>
        /// 音频分类。默认 SFX。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "类别")]
        public AudioCategoryName Category { get; set; } = AudioCategoryName.SFX;

        /// <summary>
        /// 是否在组件启用时自动播放。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "自动播放")]
        public bool PlayOnStart { get; set; }

        /// <summary>
        /// 是否循环播放。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "循环")]
        public bool Loop { get; set; }

        /// <summary>
        /// 用户音量 [0, 1]。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "音量", Min = 0, Max = 1, Step = 0.05)]
        public float Volume { get; set; } = 1f;

        /// <summary>
        /// 音高 [-1, 1]。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "音高", Min = -1, Max = 1, Step = 0.05)]
        public float Pitch { get; set; } = 0f;

        /// <summary>
        /// 声像 [-1, 1]。3D 模式下自动覆盖。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "声像", Min = -1, Max = 1, Step = 0.05)]
        public float Pan { get; set; } = 0f;

        /// <summary>
        /// 是否启用 2D 空间音频。启用后根据 Node 的世界坐标计算距离衰减和声像。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "空间音频")]
        public bool Spatialized3D { get; set; }

        /// <summary>
        /// 3D 最小距离（此距离内音量不衰减）。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "3D最小距离")]
        public float MinDistance { get; set; } = 100f;

        /// <summary>
        /// 3D 最大距离（此距离外音量为 0）。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "3D最大距离")]
        public float MaxDistance { get; set; } = 1000f;

        /// <summary>
        /// 3D 声像计算范围（世界单位）。约屏幕半宽。
        /// </summary>
        [SceneProperty(Category = "Audio", Label = "3D声像计算范围")]
        public float PanRange { get; set; } = 960f;

        /// <summary>
        /// 当前播放声道句柄（可能为 null）。
        /// </summary>
        public SoundChannel CurrentChannel => _currentChannel;

        /// <summary>
        /// 是否正在播放。
        /// </summary>
        public bool IsPlaying => _currentChannel?.IsPlaying ?? false;

        // === IUpdatableSettings, IUpdatableDriver ===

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

        public event EventHandler<EventArgs> UpdateOrderChanged;

        // === 生命周期 ===

        protected internal override void OnEnable()
        {
            if (PlayOnStart)
            {
                _pendingPlayOnStart = true;
            }
        }

        protected internal override void OnDisable()
        {
            // 暂停当前声道（不停止，场景切换时音乐不清）
            _currentChannel?.Pause();
        }

        protected internal override void OnEnteredSceneOwner()
        {
            // 兜底：系统就绪后补 PlayOnStart
            if (_pendingPlayOnStart)
            {
                _pendingPlayOnStart = false;
                Play();
            }
        }

        /// <summary>
        /// 播放音效。
        /// </summary>
        [SceneMethod(Label = "试听", Order = 10,
            Description = "按当前剪辑/分类/音量/声像/3D 设置播放一次（会先停止上一次播放）")]
        public void Play()
        {
            if (string.IsNullOrEmpty(ClipName))
            {
                DebugLog.Warn("[AudioSource] 试听/播放失败：ClipName 为空");
                return;
            }

            var system = Audio.System;
            if (system == null)
            {
                DebugLog.Warn("[AudioSource] 试听/播放失败：音频系统未初始化（需 F6/F5 运行态）");
                return;
            }

            // 宿主提供了资产名 → 路径解析时，第一次播放自动注册剪辑（尤其是 F6 的 PlayOnStart）。
            if (system.GetClip(ClipName) == null && ClipUriResolver != null)
            {
                try
                {
                    string? uri = ClipUriResolver(ClipName);
                    if (!string.IsNullOrEmpty(uri)) system.RegisterClip(ClipName, uri);
                }
                catch (Exception ex)
                {
                    DebugLog.Warn($"[AudioSource] 自动注册剪辑《{ClipName}》失败：{ex.GetType().Name}: {ex.Message}");
                }
            }

            // 停止之前的播放
            Stop();

            if (Spatialized3D)
            {
                var transform = MountNode?.GetComponent<Transform>();
                if (transform != null)
                {
                    var pos = transform.WorldPosition;
                    _currentChannel = system.PlayAtByName(
                        ClipName,
                        new Vector2(pos.X, pos.Y),
                        MinDistance, MaxDistance, Category, Volume, Pitch, Loop);

                    if (_currentChannel != null)
                    {
                        _currentChannel.PanRange = PanRange;
                    }
                }
            }
            else
            {
                _currentChannel = system.PlayByName(
                    ClipName, Category, Volume, Pitch, Pan, Loop);
            }

            if (_currentChannel == null)
            {
                DebugLog.Warn($"[AudioSource] 试听/播放失败：剪辑《{ClipName}》未注册或加载失败" +
                              "（检查 Content 是否存在该音频，或先调用 Audio.RegisterClip）");
            }
            else
            {
                DebugLog.Info($"[AudioSource] 开始播放：《{ClipName}》 分类={Category} 音量={Volume:0.00}");
            }
        }

        /// <summary>
        /// 停止播放。
        /// </summary>
        [SceneMethod(Label = "停止", Order = 11, Description = "停止当前声道（不改变组件配置）")]
        public void Stop()
        {
            _currentChannel?.Stop();
            _currentChannel = null;
        }

        /// <summary>
        /// 暂停播放。
        /// </summary>
        [SceneMethod(Label = "暂停", Order = 12, Description = "暂停当前声道（保留播放进度）")]
        public void Pause()
        {
            _currentChannel?.Pause();
        }

        /// <summary>
        /// 恢复播放。
        /// </summary>
        [SceneMethod(Label = "继续", Order = 13, Description = "从暂停处恢复当前声道")]
        public void Resume()
        {
            _currentChannel?.Resume();
        }

        /// <summary>
        /// 淡出停止。
        /// </summary>
        public void FadeOut(float seconds)
        {
            _currentChannel?.FadeOut(seconds);
        }

        // === IUpdatableSettings, IUpdatableDriver.Update ===

        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled) return;

            // 3D 空间音频：每帧推送世界坐标
            if (Spatialized3D && _currentChannel != null)
            {
                var transform = MountNode?.GetComponent<Transform>();
                if (transform != null)
                {
                    var pos = transform.WorldPosition;
                    _currentChannel.WorldPos = new Vector2(pos.X, pos.Y);
                    _currentChannel.PanRange = PanRange;
                }
            }
        }

        protected override void Disposing(bool isDisposing)
        {
            Stop();
            base.Disposing(isDisposing);
        }
    }
}
