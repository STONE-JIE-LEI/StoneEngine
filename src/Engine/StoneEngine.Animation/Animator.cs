using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 动画输出绑定接口：将播放器计算出的当前帧应用到具体目标（Sprite、自定义渲染器等）。
    /// 实现该接口可扩展 Animator 的输出目标，无需修改 Animator 本身。
    /// </summary>
    public interface IAnimationOutput
    {
        /// <summary>应用指定帧到目标。clip 用于提供帧外的共享数据（如默认纹理）。</summary>
        void ApplyFrame(AnimationFrame frame, AnimationClip clip);
    }

    /// <summary>
    /// 支持混合输出的动画输出扩展接口：在 <see cref="Animator.CrossFade(string, float)"/> 过渡期间被调用，
    /// 由实现自行决定两剪辑当前帧的混合方式（例如按权重对两张叠加的 Sprite 做 Alpha 渐变）。
    /// 未实现本接口的输出按权重阈值选帧：权重 &lt; 0.5 时继续显示出场剪辑，之后切换为入场剪辑。
    /// </summary>
    public interface IAnimationBlendOutput : IAnimationOutput
    {
        /// <summary>按权重应用两剪辑的当前帧。weight 为 0 时完全显示出场帧，为 1 时完全显示入场帧。</summary>
        /// <param name="fromFrame">出场剪辑当前帧。</param>
        /// <param name="fromClip">出场剪辑。</param>
        /// <param name="toFrame">入场剪辑当前帧。</param>
        /// <param name="toClip">入场剪辑。</param>
        /// <param name="weight">混合权重（0~1）。</param>
        void ApplyBlend(AnimationFrame fromFrame, AnimationClip fromClip, AnimationFrame toFrame, AnimationClip toClip, float weight);
    }

    /// <summary>
    /// 默认输出实现：将帧应用到同节点上的 <see cref="Sprite"/> 组件。
    /// 帧纹理优先级：frame.Texture &gt; clip.Texture；二者都为 null 时保持 Sprite 现有纹理不变。
    /// </summary>
    public sealed class SpriteAnimationOutput : IAnimationOutput
    {
        private readonly Sprite _sprite;
        private Texture2D? _lastAppliedTexture;

        public Sprite Target => _sprite;

        public SpriteAnimationOutput(Sprite sprite)
        {
            _sprite = sprite ?? throw new ArgumentNullException(nameof(sprite));
        }

        /// <inheritdoc/>
        public void ApplyFrame(AnimationFrame frame, AnimationClip clip)
        {
            if (_sprite == null) return;

            Texture2D? tex = frame.Texture ?? clip.Texture;
            if (tex != null && tex != _lastAppliedTexture)
            {
                _sprite.SetTexture(tex);
                _lastAppliedTexture = tex;
            }
            _sprite.SourceRectangle = frame.SourceRectangle;
        }

        /// <summary>重置内部缓存（例如输出目标纹理被外部替换后调用，强制下一次 Apply 重新绑定纹理）。</summary>
        public void Invalidate() => _lastAppliedTexture = null;
    }

    /// <summary>
    /// 帧动画驱动组件：挂载到 Node 上，持有一组命名剪辑，按当前播放剪辑驱动
    /// <see cref="IAnimationOutput"/>（默认绑定到同节点的 <see cref="Sprite"/>）。
    /// </summary>
    /// <remarks>
    /// 设计要点：
    /// 1) <see cref="UniqueComponentAttribute"/> 标记 → 同一 Node 仅可挂载一个 Animator；
    /// 2) 实现 <see cref="IUpdateable"/> → 由 NodeTree 按节点的 TimeScale 自动驱动（无需手动 Update）；
    /// 3) 内部组合 <see cref="AnimationPlayer"/>，仅负责"剪辑库管理 + 输出绑定"，时间逻辑全部委托给 Player；
    /// 4) 输出目标通过 <see cref="IAnimationOutput"/> 抽象，便于扩展到非 Sprite 渲染目标。
    /// </remarks>
    [UniqueComponent]
    [DependsOn(typeof(Sprite), isSoftDependency: false)]
    public class Animator : Component, IUpdatableSettings, IUpdatableDriver, IAnimationClipHost
    {
        private readonly Dictionary<string, AnimationClip> _clips = new(StringComparer.Ordinal);
        private readonly AnimationPlayer _player = new();
        private readonly AnimationPlayer _fadeOutPlayer = new();
        private IAnimationOutput? _output;
        private string? _currentClipName;
        private string? _autoPlayOnInitialize;
        private bool _outputResolved;
        private bool _isFading;
        private float _fadeDuration;
        private float _fadeElapsed;
        private int _updateOrder;

        // ===== 属性轨道驱动（Unity 式：.anim 内同时含帧序列与属性关键帧轨道）=====
        /// <summary>轨道执行器（节点上的 TrackPlayer；由本组件掌控时间——只 Seek 绝不 Play，避免双时间轴/双缩放）。</summary>
        private TrackPlayer? _trackPlayer;
        /// <summary>当前剪辑的轨道是否已绑定到 <see cref="_trackPlayer"/>。</summary>
        private bool _tracksBound;

        /// <summary>
        /// 构造：把<b>主播放器</b>的生命周期事件转发为 <see cref="IAnimationClipHost"/> 的带剪辑名事件。
        /// 只监听主播放器（= 入场/当前剪辑），不监听 <c>_fadeOutPlayer</c>——与旧状态机只订阅 Player 的语义一致。
        /// </summary>
        public Animator()
        {
            _player.Started += (_, _) => ClipStarted?.Invoke(ClipNameOfPlayer());
            _player.Completed += (_, _) => ClipCompleted?.Invoke(ClipNameOfPlayer());
            _player.LoopCompleted += (_, _) => ClipLoopCompleted?.Invoke(ClipNameOfPlayer());
            _player.EventTriggered += (_, e) => ClipEventTriggered?.Invoke(e.Clip?.Name ?? ClipNameOfPlayer(), e.Event);
        }

        private string ClipNameOfPlayer() => _player.Clip?.Name ?? _currentClipName ?? string.Empty;

        /// <summary>内部播放器，承载时间推进/帧计算/事件触发的纯逻辑。可直接订阅其事件。</summary>
        public AnimationPlayer Player => _player;

        /// <summary>当前正在播放的剪辑名称；未播放时为 null。</summary>
        public string? CurrentClipName => _currentClipName;

        /// <summary><see cref="IAnimationClipHost"/>：当前剪辑内归一化进度（委托 <see cref="AnimationPlayer.NormalizedTime"/>）。</summary>
        public float NormalizedTime => _player.NormalizedTime;

        /// <summary><see cref="IAnimationClipHost"/>：当前播放速率倍率（读写 <see cref="AnimationPlayer.PlaybackSpeed"/>；Play/CrossFade 不清零）。</summary>
        public float PlaybackSpeed
        {
            get => _player.PlaybackSpeed;
            set => _player.PlaybackSpeed = value;
        }

        /// <summary><see cref="IAnimationClipHost"/>：Animator 恒就绪。</summary>
        public bool IsReady => true;

        /// <summary>当前正在播放的剪辑；未播放时为 null。</summary>
        public AnimationClip? CurrentClip => _player.Clip;

        /// <summary>是否正在播放。</summary>
        public bool IsPlaying => _player.IsPlaying;

        /// <summary>是否暂停。</summary>
        public bool IsPaused => _player.IsPaused;

        /// <summary>是否已结束（仅 Once/ClampForever 模式下出现）。</summary>
        public bool IsFinished => _player.IsFinished;

        /// <summary>已注册的剪辑名称只读集合。</summary>
        public IReadOnlyDictionary<string, AnimationClip> Clips => _clips;

        /// <summary>当前剪辑库中的剪辑数量。</summary>
        public int ClipCount => _clips.Count;

        /// <summary>是否处于 CrossFade 淡入淡出过渡中。</summary>
        public bool IsFading => _isFading;

        /// <summary>
        /// 淡入淡出权重（0 = 仍在出场剪辑，1 = 完全进入入场剪辑）。
        /// 过渡期间两个剪辑并行推进；权重按已流逝时间占过渡时长的比例线性增长。
        /// </summary>
        public float FadeWeight => _fadeDuration > 0f ? Math.Min(1f, _fadeElapsed / _fadeDuration) : 1f;

        /// <summary>当前淡入淡出的总时长（秒）；未在过渡中为 0。</summary>
        public float FadeDuration => _isFading ? _fadeDuration : 0f;

        /// <summary>
        /// 输出绑定。若在 Initialize 之前未显式设置，Initialize 时会自动查找同节点的 Sprite 并创建 <see cref="SpriteAnimationOutput"/>。
        /// 设为 null 可禁用输出（仅推进播放器逻辑，不渲染）。
        /// </summary>
        public IAnimationOutput? Output
        {
            get => _output;
            set
            {
                _output = value;
                _outputResolved = value != null;
            }
        }

        /// <summary>
        /// 引擎级 IUpdateable：更新顺序。值越小越先更新（与 Node 的 ComponentCollection 排序规则一致）。
        /// </summary>
        public int UpdateOrder
        {
            get => _updateOrder;
            set
            {
                if (_updateOrder == value) return;
                _updateOrder = value;
                OnUpdateOrderChanged(this, EventArgs.Empty);
            }
        }

        // ==================== 场景资产集成（检查器可编辑属性 + .anim 装载）====================

        /// <summary>动画剪辑资源名（.anim，JSON 格式：图集/序列帧 + 播放参数 + 事件；场景持久化）。装载见 <see cref="LoadClipJson"/>。</summary>
        [SceneProperty(Category = "Animation", Label = "剪辑", Order = 10, AssetType = ScenePropertyAssetType.Animation)]
        public string? ClipName { get; set; }

        /// <summary>装载剪辑后是否自动播放（默认 true）。</summary>
        [SceneProperty(Category = "Animation", Label = "自动播放", Order = 11)]
        public bool AutoPlay { get; set; } = true;

        /// <summary>播放速度倍率（1 = 原速；≤0 回退 1）。</summary>
        [SceneProperty(Category = "Animation", Label = "速度", Order = 12, Min = 0.01, Max = 8, Step = 0.1)]
        public float Speed
        {
            get => _player.PlaybackSpeed;
            set => _player.PlaybackSpeed = value <= 0f ? 1f : value;
        }

        /// <summary>
        /// 装载一个已构建的动画剪辑（.sepa 图集转换等场景的入口）：
        /// 停止并清空剪辑库 → 注册新剪辑 →（<see cref="AutoPlay"/> 时）立即播放。
        /// </summary>
        /// <summary>
        /// 确保当前剪辑的属性轨道已绑定到节点上的 <see cref="TrackPlayer"/>：
        /// 无轨道则清空绑定；有轨道则取节点唯一 TrackPlayer → 清旧绑定 → 逐条物化绑定。
        /// （目标组件缺失只告警跳过，不抛。）
        /// </summary>
        private void EnsureTracksBound()
        {
            var clip = CurrentClip;
            if (clip == null || clip.Tracks.Count == 0)
            {
                ClearTracks();
                return;
            }
            if (_tracksBound && _trackPlayer != null) return;

            var node = MountNode;
            if (node == null) return;

            _trackPlayer = node.GetOrAddTrackPlayer();
            _trackPlayer.ClearBindings();
            var warnings = new List<string>();
            foreach (var track in clip.Tracks)
                TrackBindingFactory.Bind(node, _trackPlayer, track, warnings);
            foreach (var w in warnings)
                Core.DebugLog.Warn(w);
            _tracksBound = true;
            // 立即按当前时间求值一次，避免播放前属性停留在旧值
            _trackPlayer.Seek(_player.CurrentTime);
        }

        /// <summary>解除轨道绑定（停止/清空剪辑时调用）。</summary>
        private void ClearTracks()
        {
            if (_trackPlayer != null && _tracksBound)
                _trackPlayer.ClearBindings();
            _tracksBound = false;
        }

        public AnimationClip? LoadClip(AnimationClip? clip, string? fallbackName)
        {
            if (clip == null) return null;
            Stop();
            ClearClips();
            AddClip(clip);
            ClipName = fallbackName;           // 保持文档引用与装载结果一致（普通 setter，不触发编辑器管线）
            _player.PlaybackSpeed = clip.Speed > 0f ? clip.Speed : 1f;   // clip 级默认速度（状态机会按 state.Speed 覆盖）
            if (AutoPlay) Play(clip.Name);     // Play 自带 Enabled/输出绑定保险
            else PlayOnInitialize(clip.Name);  // 不自动播放：声明首播，Initialize 时生效
            // ★ 属性轨道绑定延迟到下一次 Update：EnsureTracksBound 会 AddComponent<TrackPlayer>，
            //   若在"组件集合枚举中"调用（如装配期 binder 遍历）会抛 Collection was modified。
            //   Update 由 Node.Update 的组件快照驱动 ⇒ 该时机修改集合安全。
            _tracksBound = false;
            return clip;
        }

        /// <summary>
        /// 从 .anim JSON 文本装载剪辑（<see cref="LoadClip"/> 的 JSON 便捷入口）。
        /// 返回 null 表示解析失败（详见 warnings）。
        /// </summary>
        public AnimationClip? LoadClipJson(string json, string? fallbackName, Core.IResourceManager? rm, List<string>? warnings)
            => LoadClip(AnimationClipJson.LoadFromJson(json, fallbackName ?? "clip", rm, warnings), fallbackName);

        /// <summary>
        /// <b>清空当前剪辑并停止播放</b>（检查器「剪辑 =（无）」/ 运行时终止动画的显式入口）。
        /// 与 <see cref="LoadClip"/> 的失败路径区分：LoadClip(null) 不动现状，ClearClip 主动清空
        /// （否则检查器把剪辑改成「（无）」后旧剪辑仍在播放）。
        /// </summary>
        [SceneMethod(Label = "清空剪辑", Order = 40, Description = "停止播放 + 清空剪辑库 + 剪辑引用置空")]
        public void ClearClip()
        {
            Stop();
            ClearClips();
            ClipName = null;
            ClearTracks();
        }

        // ==================== 检查器「方法」面板入口（SceneMethod：仅无参方法）====================

        /// <summary>
        /// 从头重播当前剪辑（无参；检查器「方法」面板用）。无当前剪辑时不动作。
        /// </summary>
        [SceneMethod(Label = "重播", Order = 10, Description = "从第 0 帧重播当前剪辑（无当前剪辑时不动作）")]
        public void Restart()
        {
            if (_currentClipName != null && _clips.TryGetValue(_currentClipName, out var clip))
            {
                // ★ 重播也要重绑轨道：TrackPlayer 的时间被 Seek 回 0，但绑定本身留着没坏——
                //   这里显式解绑再让 Update 重绑，保证"重播 = 轨道也从 0 重新求值"。
                ClearTracks();
                _player.Play(clip);
                ApplyCurrentFrame();
            }
        }

        /// <summary>
        /// 设置组件初始化后自动播放的剪辑名称。
        /// 用于在构造 Animator（但 Node/Sprite 尚未就绪）时声明首播剪辑，避免竞态。
        /// </summary>
        public void PlayOnInitialize(string? clipName) => _autoPlayOnInitialize = clipName;

        /// <summary>注册一个剪辑到剪辑库。重名将被覆盖。</summary>
        public void AddClip(AnimationClip clip)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            _clips[clip.Name] = clip;
        }

        /// <summary>移除指定名称的剪辑。若该剪辑正在播放将先停止播放。</summary>
        public bool RemoveClip(string name)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (_currentClipName == name)
            {
                Stop();
            }
            return _clips.Remove(name);
        }

        /// <summary>获取指定名称的剪辑；不存在返回 null。</summary>
        public AnimationClip? GetClip(string name)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            return _clips.TryGetValue(name, out var clip) ? clip : null;
        }

        /// <summary>是否存在指定名称的剪辑。</summary>
        public bool HasClip(string name) => name != null && _clips.ContainsKey(name);

        /// <summary>清空剪辑库并停止播放。</summary>
        public void ClearClips()
        {
            Stop();            _clips.Clear();
        }

        /// <summary>播放指定名称的剪辑（从头开始）。</summary>
        public void Play(string name)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (!_clips.TryGetValue(name, out var clip))
                throw new KeyNotFoundException($"Animation clip '{name}' not found in Animator on node '{MountNode?.Name}'.");

            // ===== 保险 1：Play 调用时强制启用组件 + 确保输出绑定
            // 防止 Initialize 因时序未被触发导致 Enabled=false 或 Sprite 未绑定
            if (!Enabled) Enabled = true;
            _currentClipName = name;
            EnsureOutputResolved();
            CancelFade();
            // ★ 换剪辑必须**解绑旧剪辑的属性轨道**：否则 Update 会拿新剪辑的时间继续 Seek 旧绑定
            //   （新剪辑若 Loop，时间每轮回 0 ⇒ 旧轨道被反复扫一遍 ⇒ 用户实测
            //   "切到 Idle 后 Land 的 sprite.position 还在上下插值"）。
            //   这里只解绑（不 AddComponent）⇒ 在任何上下文调用都安全；
            //   新剪辑若也有轨道，由下一次 Update 的 EnsureTracksBound 重新绑定。
            ClearTracks();
            _player.Play(clip);
            // 立即应用第一帧，避免首帧延迟到下一次 Update
            ApplyCurrentFrame();
        }

        /// <summary>从指定时间（秒）开始播放指定名称的剪辑。</summary>
        public void Play(string name, float startTime)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (!_clips.TryGetValue(name, out var clip))
                throw new KeyNotFoundException($"Animation clip '{name}' not found in Animator on node '{MountNode?.Name}'.");

            if (!Enabled) Enabled = true;
            _currentClipName = name;
            EnsureOutputResolved();
            CancelFade();
            ClearTracks();      // ★ 同上：换剪辑先解绑旧轨道
            _player.Play(clip, startTime);
            ApplyCurrentFrame();
        }

        /// <summary>暂停播放（保留时间与帧索引）。</summary>
        [SceneMethod(Label = "暂停", Order = 20, Description = "暂停播放（保留时间与帧索引，可用「继续」恢复）")]
        public void Pause() => _player.Pause();

        /// <summary>从暂停恢复。</summary>
        [SceneMethod(Label = "继续", Order = 21, Description = "从暂停处恢复播放")]
        public void Resume() => _player.Resume();

        /// <summary>停止播放并重置时间。</summary>
        [SceneMethod(Label = "停止", Order = 30, Description = "停止播放并重置时间（当前剪辑名清空）")]
        public void Stop()
        {
            CancelFade();
            _player.Stop();
            _currentClipName = null;
            ClearTracks();   // 停止时解除轨道绑定
        }

        /// <summary>
        /// 切换播放的剪辑，在 <paramref name="fadeInDuration"/> 秒内淡入淡出。
        /// 过渡期间旧剪辑（出场）与新剪辑（入场）并行推进：
        /// 输出目标实现 <see cref="IAnimationBlendOutput"/> 时按权重混合两帧；
        /// 否则前半段继续显示出场剪辑、后半段显示入场剪辑。
        /// 当前未在播放、剪辑不存在或时长 ≤ 0 时退化为立即切换（等同 <see cref="Play(string)"/>）。
        /// </summary>
        /// <param name="name">目标剪辑名称。</param>
        /// <param name="fadeInDuration">过渡时长（秒）。</param>
        public void CrossFade(string name, float fadeInDuration = 0f)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (!_clips.TryGetValue(name, out var toClip))
                throw new KeyNotFoundException($"Animation clip '{name}' not found in Animator on node '{MountNode?.Name}'.");

            if (!Enabled) Enabled = true;
            EnsureOutputResolved();

            bool canFade = fadeInDuration > 0f
                && _player.Clip != null
                && _player.IsPlaying
                && !string.Equals(_currentClipName, name, StringComparison.Ordinal);

            if (!canFade)
            {
                CancelFade();
                _currentClipName = name;
                ClearTracks();      // ★ 换剪辑先解绑旧轨道（见 Play 处说明）
                _player.Play(toClip);
                ApplyCurrentFrame();
                return;
            }

            // 把当前剪辑移交给出场播放器（保留时间进度与速率），随后立即开始播放目标剪辑。
            AnimationClip fromClip = _player.Clip!;
            _fadeOutPlayer.Stop();
            _fadeOutPlayer.PlaybackSpeed = _player.PlaybackSpeed;
            _fadeOutPlayer.Play(fromClip, _player.Time);
            _isFading = true;
            _fadeDuration = fadeInDuration;
            _fadeElapsed = 0f;
            _currentClipName = name;
            // ★ 交叉淡化期间也不保留旧剪辑的属性轨道：轨道**不参与混合**（引擎只混帧），
            //   留着它只会拿新剪辑的时间继续跑（正是用户实测的现象）⇒ 淡化一开始就停用旧轨道。
            ClearTracks();
            _player.Play(toClip);
            ApplyCurrentFrame();
        }

        /// <summary>取消进行中的淡入淡出（保留入场剪辑的播放状态，丢弃出场剪辑）。</summary>
        private void CancelFade()
        {
            if (!_isFading) return;
            _isFading = false;
            _fadeDuration = 0f;
            _fadeElapsed = 0f;
            _fadeOutPlayer.Stop();
        }

        /// <summary>引擎每帧调用：推进播放器时间并应用帧输出。</summary>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled)
            {
                // ===== 保险 2a：组件仍处于禁用状态但有首播待执行，说明 Initialize 因某种原因没被调用。
                // 立刻启用，让后续逻辑继续推进。
                if (_autoPlayOnInitialize != null)
                    Enabled = true;
                else
                    return;
            }
            EnsureOutputResolved();

            // ===== 保险 2b：若 PlayOnInitialize 登记的首播尚未兑现（Initialize 没跑），就在第一次 Update 里兑现。
            // 保证无论 Initialize 时序如何，首次登记的 clip 都能播放。
            if (_autoPlayOnInitialize != null && _clips.TryGetValue(_autoPlayOnInitialize, out var clip))
            {
                _currentClipName = _autoPlayOnInitialize;
                _autoPlayOnInitialize = null;          // 兑现一次即清
                _player.Play(clip);
                ApplyCurrentFrame();
            }

            // GameTime 已由 NodeTree 按节点的 TimeScale 缩放，这里直接使用即可。
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            if (dt <= 0f) return;

            // 淡入淡出期间两个播放器并行推进（出场剪辑按自身速率继续播放/循环）
            if (_isFading)
            {
                _fadeElapsed += dt;
                _fadeOutPlayer.Update(dt);
            }

            _player.Update(dt);
            ApplyCurrentFrame();

            // 属性轨道：延迟绑定（安全时机——本方法由组件快照驱动，不处于任何集合枚举中）
            // ★ 条件只判 `!_tracksBound`：**不能**再附加 `CurrentClip.Tracks.Count > 0`——
            //   否则切到"无轨道剪辑"时这里既不重绑也不解绑，旧绑定会残留（用户实测的 Land 轨道复活）。
            //   EnsureTracksBound 自己会处理"当前剪辑无轨道 ⇒ ClearTracks"。
            if (!_tracksBound)
                EnsureTracksBound();

            // 属性轨道：由本组件掌控时间——只 Seek（内部 ApplyAll），绝不 Play
            //   （TrackPlayer.Update 仅在自身 IsPlaying 时推进；若 Play 会形成第二时间轴 + 双重 TimeScale 缩放）
            if (_tracksBound && _trackPlayer != null)
                _trackPlayer.Seek(_player.CurrentTime);

            if (_isFading && _fadeElapsed >= _fadeDuration)
            {
                CancelFade();
            }
        }

        /// <inheritdoc/>
        protected override void InitializeCore()
        {
            base.InitializeCore(); // Component.Initialize 会设置 Enabled=true 并触发 OnEnable
            EnsureOutputResolved();

            if (_autoPlayOnInitialize != null && _clips.TryGetValue(_autoPlayOnInitialize, out var clip))
            {
                _currentClipName = _autoPlayOnInitialize;
                _player.Play(clip);
                ApplyCurrentFrame();
            }
        }

        /// <summary>确保输出绑定已解析：若未显式设置，尝试从同节点查找 Sprite。</summary>
        private void EnsureOutputResolved()
        {
            if (_outputResolved) return;
            if (MountNode == null) return;

            var sprite = MountNode.GetComponent<Sprite>();
            if (sprite != null)
            {
                _output = new SpriteAnimationOutput(sprite);
            }
            _outputResolved = true; // 即使没找到 Sprite 也标记为已解析，避免每帧重复查找
        }

        /// <summary>
        /// 将播放器当前帧应用到输出目标。
        /// 淡入淡出期间：输出实现 <see cref="IAnimationBlendOutput"/> 时按权重混合两剪辑的当前帧；
        /// 否则权重 &lt; 0.5 继续显示出场剪辑，≥ 0.5 切换为入场剪辑（普通输出的近似过渡）。
        /// </summary>
        private void ApplyCurrentFrame()
        {
            if (_output == null) return;

            if (_isFading)
            {
                AnimationClip? fromClip = _fadeOutPlayer.Clip;
                AnimationClip? toClip = _player.Clip;
                bool fromValid = fromClip != null && _fadeOutPlayer.FrameIndex >= 0;
                bool toValid = toClip != null && _player.FrameIndex >= 0;

                if (fromValid && toValid && _output is IAnimationBlendOutput blend)
                {
                    blend.ApplyBlend(_fadeOutPlayer.CurrentFrame, fromClip!, _player.CurrentFrame, toClip!, FadeWeight);
                    return;
                }

                if (fromValid && FadeWeight < 0.5f)
                {
                    _output.ApplyFrame(_fadeOutPlayer.CurrentFrame, fromClip!);
                    return;
                }
            }

            if (_player.Clip == null || _player.FrameIndex < 0) return;
            _output.ApplyFrame(_player.CurrentFrame, _player.Clip);
        }

        // ==================== IAnimationClipHost（P3b 状态机宿主契约）====================

        /// <inheritdoc />
        public event Action<string>? ClipStarted;
        /// <inheritdoc />
        public event Action<string>? ClipCompleted;
        /// <inheritdoc />
        public event Action<string>? ClipLoopCompleted;
        /// <inheritdoc />
        public event Action<string, AnimationEvent>? ClipEventTriggered;

        /// <inheritdoc />
        void IAnimationClipHost.Seek(float seconds) => _player.Seek(seconds);

        /// <summary>UpdateOrder 变化事件（满足 IUpdateable 接口，供 ComponentCollection 排序订阅）。</summary>
        public event EventHandler<EventArgs>? UpdateOrderChanged;

        protected virtual void OnUpdateOrderChanged(object sender, EventArgs e)
        {
            UpdateOrderChanged?.Invoke(sender, e);
        }
    }
}
