using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 补间驱动组件：挂载到 Node 上，持有并每帧推进一组 <see cref="ITween"/>。
    /// <para>设计要点（与 <see cref="Animator"/> / <see cref="Timer"/> 一致）：</para>
    /// <list type="bullet">
    /// <item>标记 <see cref="UniqueComponentAttribute"/> → 同一 Node 仅一个 TweenComponent，扩展方法通过 <c>GetComponent&lt;TweenComponent&gt;()</c> 复用；</item>
    /// <item>实现 <see cref="IUpdatableDriver"/> → 由 NodeTree 按节点的 TimeScale 自动驱动，无需手动 Update；</item>
    /// <item>内部只负责"托管 + 推进 + 自动清理结束的一次性补间"，时间逻辑全部在 <see cref="Tween{T}"/> 中；</item>
    /// <item>两种数据来源：① 代码创建的补间（<see cref="TweenExtensions"/>，运行时 API）；
    /// ② 场景资产里的 <see cref="TweenSpecs"/>（检查器可编辑，播放时物化为 Tween）。两者互不干扰。</item>
    /// </list>
    /// </summary>
    [UniqueComponent]
    public sealed class TweenComponent : Component, IUpdatableSettings, IUpdatableDriver
    {
        /// <summary>一条已物化的资产补间：保留 Spec 与 setter，Play 时可用固定起点重放。</summary>
        private sealed class SpecTween
        {
            public TweenSpec Spec = null!;
            public ITween Tween = null!;
            public Action ApplyFrom = null!;
        }

        private readonly List<ITween> _tweens = new List<ITween>();          // 代码创建
        private readonly List<SpecTween> _specTweens = new List<SpecTween>(); // 资产创作
        private readonly List<string> _warnings = new List<string>();

        private List<TweenSpec> _tweenSpecs = new List<TweenSpec>();
        private long _specSignature = -1;
        private int _updateOrder;
        private bool _started;
        private bool _paused;
        private bool _autoStarted;

        /// <summary>
        /// 场景资产中的补间列表（检查器可增删/编辑）。播放时按列表顺序物化；
        /// 结构或字段变化会在下一帧自动重建（编辑期即时反馈）。
        /// </summary>
        [SceneProperty(Category = "Tween", Label = "补间", Order = 10)]
        public List<TweenSpec> TweenSpecs
        {
            get { return _tweenSpecs; }
            set { _tweenSpecs = value ?? new List<TweenSpec>(); }
        }

        /// <summary>进入运行后是否自动播放 <see cref="TweenSpecs"/>（默认 true；列表为空时无副作用）。</summary>
        [SceneProperty(Category = "Tween", Label = "自动播放", Order = 11)]
        public bool AutoPlay { get; set; } = true;

        /// <summary>首次自动播放时是否直接以暂停态开始（默认 false）。</summary>
        [SceneProperty(Category = "Tween", Label = "启动即暂停", Order = 12)]
        public bool StartPaused { get; set; }

        /// <summary>当前托管的代码创建补间（只读快照；不含 <see cref="TweenSpecs"/> 物化出的补间）。</summary>
        public IReadOnlyList<ITween> Tweens => _tweens;

        /// <summary>已物化的资产补间数量（含正在播放与已暂停的）。</summary>
        public int SpecTweenCount => _specTweens.Count;

        /// <summary>托管中的补间总数（代码创建 + 资产创作）。</summary>
        public int Count => _tweens.Count + _specTweens.Count;

        /// <summary>是否有补间在推进（暂停时仍为 false）。</summary>
        public bool IsPlaying => _started && !_paused && Count > 0;

        /// <summary>是否处于暂停态（组件级暂停会冻结全部补间）。</summary>
        public bool IsPaused => _paused;

        /// <summary>是否已开始播放且当前没有任何活动补间（自然播完或列表为空）。</summary>
        public bool IsFinished => _started && !_paused && Count == 0;

        /// <summary>
        /// 加入一个补间。若它尚未开始播放且未结束，会自动 <see cref="ITween.Play"/>（捕获起点并立即生效）。
        /// 若已手动 Play 过则不再重复驱动。
        /// </summary>
        public ITween Add(ITween tween)
        {
            if (tween == null) throw new ArgumentNullException(nameof(tween));
            _tweens.Add(tween);
            if (!tween.IsPlaying && !tween.IsFinished)
                tween.Play();
            return tween;
        }

        /// <summary>移除指定补间（不触发其 Completed）。</summary>
        public bool Remove(ITween tween) => tween != null && _tweens.Remove(tween);

        /// <summary>清空全部补间（代码创建 + 资产创作），并复位播放状态。</summary>
        public void Clear()
        {
            _tweens.Clear();
            _specTweens.Clear();
            _started = false;
            _paused = false;
            // 阻止 AutoPlay 在下一帧把刚清掉的补间又拉起来（要重新播放请显式 Play）
            _autoStarted = true;
        }

        /// <summary>
        /// 按 <see cref="TweenSpecs"/> 重建并从头播放。固定起点的条目会先写入 <see cref="TweenSpec.From"/>
        /// 再起播，确保每次重播都从同一端点开始。
        /// </summary>
        [SceneMethod(Label = "播放", Order = 10, Description = "按补间列表重建并从头播放（固定起点条目先写入 From）")]
        public void Play()
        {
            _autoStarted = true;
            _started = true;
            _paused = false;
            RebuildSpecTweens();
            StartSpecTweens();
            if (StartPaused)
                Pause();
        }

        /// <summary>暂停全部补间（保留进度，<see cref="Resume"/> 继续）。</summary>
        [SceneMethod(Label = "暂停", Order = 20, Description = "冻结全部补间的进度，保留当前值")]
        public void Pause()
        {
            if (!_started) return;
            _paused = true;
            for (int i = 0; i < _specTweens.Count; i++)
                _specTweens[i].Tween.Pause();
            for (int i = 0; i < _tweens.Count; i++)
                _tweens[i].Pause();
        }

        /// <summary>从暂停处恢复。</summary>
        [SceneMethod(Label = "继续", Order = 21, Description = "从暂停处继续推进")]
        public void Resume()
        {
            if (!_started) return;
            _paused = false;
            for (int i = 0; i < _specTweens.Count; i++)
            {
                var t = _specTweens[i].Tween;
                if (t.IsPaused) t.Resume();
                else if (!t.IsPlaying && !t.IsFinished) t.Play();
            }
            for (int i = 0; i < _tweens.Count; i++)
                _tweens[i].Resume();
        }

        /// <summary>停止播放并清空已物化的补间（不写回起点值；再次 <see cref="Play"/> 会重建）。</summary>
        [SceneMethod(Label = "停止", Order = 30, Description = "停止全部补间并清空运行时实例（可再次播放）")]
        public void Stop()
        {
            _autoStarted = true;
            _started = false;
            _paused = false;
            for (int i = 0; i < _specTweens.Count; i++)
                _specTweens[i].Tween.Stop();
            for (int i = 0; i < _tweens.Count; i++)
                _tweens[i].Stop();
            _specTweens.Clear();
            _tweens.Clear();
        }

        /// <summary>停止后立即从头播放。</summary>
        [SceneMethod(Label = "重播", Order = 31, Description = "清空运行时实例并从头播放补间列表")]
        public void Restart()
        {
            Stop();
            Play();
        }

        /// <inheritdoc/>
        [SceneProperty(Category = "Tween", Label = "更新顺序", Order = 90)]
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

        /// <summary>Update 顺序变更事件（满足 IUpdatableSettings 接口）。</summary>
        public event EventHandler<EventArgs>? UpdateOrderChanged;

        /// <summary>
        /// 引擎每帧调用：按节点 TimeScale 推进补间；首次进入时按 <see cref="AutoPlay"/> 自动起播；
        /// 检查器改动 <see cref="TweenSpecs"/> 后按内容指纹自动重建。
        /// </summary>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled) return;

            SyncSpecsIfChanged();

            if (!_autoStarted && AutoPlay && _tweenSpecs.Count > 0)
                Play();

            // GameTime 已由 NodeTree 按节点的 TimeScale 缩放，这里直接使用
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            if (dt <= 0f) return;

            if (_paused) return;

            // 倒序遍历以便安全移除已结束的补间
            for (int i = _specTweens.Count - 1; i >= 0; i--)
            {
                var st = _specTweens[i];
                st.Tween.Update(dt);
                if (st.Tween.IsFinished)
                    _specTweens.RemoveAt(i);
            }

            for (int i = _tweens.Count - 1; i >= 0; i--)
            {
                var t = _tweens[i];
                t.Update(dt);
                if (t.IsFinished)
                    _tweens.RemoveAt(i);
            }
        }

        /// <summary>按 Spec 列表重建运行时 Tween（不做播放；Play 负责起播）。</summary>
        private void RebuildSpecTweens()
        {
            _specTweens.Clear();
            var node = MountNode;
            if (node == null) return;

            for (int i = 0; i < _tweenSpecs.Count; i++)
            {
                var spec = _tweenSpecs[i];
                if (spec == null || !spec.Enabled) continue;

                float duration = Math.Max(0f, spec.Duration);
                if (TweenSpec.IsVectorChannel(spec.Channel))
                {
                    if (!TryResolveVectorChannel(node, spec.Channel, out var getV, out var setV, out string vReason))
                    {
                        WarnOnce($"[Tween] 通道 {spec.Channel} 不可用（{vReason}），已跳过。");
                        continue;
                    }

                    var vectorTween = Tween.To(getV, setV, spec.ToVector, duration, spec.Ease);
                    vectorTween.Delay = Math.Max(0f, spec.Delay);
                    vectorTween.LoopMode = spec.LoopMode;
                    vectorTween.RepeatCount = spec.LoopMode == TweenLoopMode.None ? 0 : spec.RepeatCount;
                    _specTweens.Add(new SpecTween
                    {
                        Spec = spec,
                        Tween = vectorTween,
                        ApplyFrom = () => setV(spec.FromVector),
                    });
                }
                else
                {
                    if (!TryResolveChannel(node, spec.Channel, out var get, out var set, out string reason))
                    {
                        WarnOnce($"[Tween] 通道 {spec.Channel} 不可用（{reason}），已跳过。");
                        continue;
                    }

                    var tween = Tween.To(get, set, spec.To, duration, spec.Ease);
                    tween.Delay = Math.Max(0f, spec.Delay);
                    tween.LoopMode = spec.LoopMode;
                    tween.RepeatCount = spec.LoopMode == TweenLoopMode.None ? 0 : spec.RepeatCount;
                    _specTweens.Add(new SpecTween
                    {
                        Spec = spec,
                        Tween = tween,
                        ApplyFrom = () => set(spec.From),
                    });
                }
            }
        }

        /// <summary>起播全部已物化的资产补间（固定起点先写 From，让 Tween.Play 捕获到该值）。</summary>
        private void StartSpecTweens()
        {
            for (int i = 0; i < _specTweens.Count; i++)
            {
                var st = _specTweens[i];
                if (!st.Spec.UseCurrentAsStart)
                    st.ApplyFrom();
                st.Tween.Play();
            }
        }

        /// <summary>
        /// 检查器改动列表后重建：播放中则重建并从当前节拍继续（固定起点重写 From）；
        /// 未播放则只记指纹，等 Play/自动播放时再物化。
        /// </summary>
        private void SyncSpecsIfChanged()
        {
            long signature = ComputeSignature(_tweenSpecs);
            if (signature == _specSignature) return;
            _specSignature = signature;
            if (!_started) return;

            RebuildSpecTweens();
            if (_paused)
            {
                for (int i = 0; i < _specTweens.Count; i++)
                    _specTweens[i].Tween.Pause();
            }
            else
            {
                StartSpecTweens();
            }
        }

        /// <summary>把 Vector2 通道解析为 getter/setter（Position / Scale）。</summary>
        private bool TryResolveVectorChannel(Node node, TweenChannel channel,
            out Func<Vector2> get, out Action<Vector2> set, out string reason)
        {
            reason = string.Empty;
            var transform = node.Transform;
            switch (channel)
            {
                case TweenChannel.Position:
                    get = () => transform.GetPosition2D();
                    set = v => transform.SetPosition2D(v);
                    return true;
                case TweenChannel.Scale:
                    get = () => transform.GetScale2D();
                    set = v => transform.SetScale2D(v);
                    return true;
                default:
                    reason = "不是 Vector2 通道";
                    break;
            }

            get = static () => Vector2.Zero;
            set = static _ => { };
            return false;
        }

        /// <summary>把通道解析为 getter/setter；目标组件缺失时返回 false（只告警一次）。</summary>
        private bool TryResolveChannel(Node node, TweenChannel channel,
            out Func<float> get, out Action<float> set, out string reason)
        {
            reason = string.Empty;
            var transform = node.Transform;
            switch (channel)
            {
                case TweenChannel.PositionX:
                    get = () => transform.X;
                    set = v => transform.X = v;
                    return true;
                case TweenChannel.PositionY:
                    get = () => transform.Y;
                    set = v => transform.Y = v;
                    return true;
                case TweenChannel.Rotation2D:
                    get = () => transform.GetRotation2D();
                    set = v => transform.SetRotation2D(v);
                    return true;
                case TweenChannel.ScaleX:
                    get = () => transform.Scale.X;
                    set = v => transform.Scale = new Vector3(v, transform.Scale.Y, transform.Scale.Z);
                    return true;
                case TweenChannel.ScaleY:
                    get = () => transform.Scale.Y;
                    set = v => transform.Scale = new Vector3(transform.Scale.X, v, transform.Scale.Z);
                    return true;
                case TweenChannel.SpriteOpacity:
                {
                    var sprite = node.GetComponent<Sprite>();
                    if (sprite == null) { reason = "节点上没有 Sprite 组件"; break; }
                    get = () => sprite.Opacity;
                    set = v => sprite.Opacity = MathHelper.Clamp(v, 0f, 1f);
                    return true;
                }
                case TweenChannel.SpriteRotation:
                {
                    var sprite = node.GetComponent<Sprite>();
                    if (sprite == null) { reason = "节点上没有 Sprite 组件"; break; }
                    get = () => sprite.Rotation;
                    set = v => sprite.Rotation = v;
                    return true;
                }
                default:
                    reason = "未知通道";
                    break;
            }

            get = static () => 0f;
            set = static _ => { };
            return false;
        }

        /// <summary>列表内容指纹：任一字段变化都触发重建（编辑期即时反馈）。</summary>
        private static long ComputeSignature(List<TweenSpec> specs)
        {
            unchecked
            {
                long h = 1469598103934665603L; // FNV-1a offset basis
                void Mix(long v)
                {
                    h ^= v;
                    h *= 1099511628211L;
                }

                Mix(specs.Count);
                for (int i = 0; i < specs.Count; i++)
                {
                    var s = specs[i];
                    if (s == null) { Mix(-1); continue; }
                    Mix((int)s.Channel);
                    Mix(s.UseCurrentAsStart ? 1 : 0);
                    Mix(BitConverter.SingleToInt32Bits(s.From));
                    Mix(BitConverter.SingleToInt32Bits(s.To));
                    Mix(BitConverter.SingleToInt32Bits(s.FromVector.X));
                    Mix(BitConverter.SingleToInt32Bits(s.FromVector.Y));
                    Mix(BitConverter.SingleToInt32Bits(s.ToVector.X));
                    Mix(BitConverter.SingleToInt32Bits(s.ToVector.Y));
                    Mix(BitConverter.SingleToInt32Bits(s.Duration));
                    Mix(BitConverter.SingleToInt32Bits(s.Delay));
                    Mix((int)s.Ease);
                    Mix((int)s.LoopMode);
                    Mix(s.RepeatCount);
                    Mix(s.Enabled ? 1 : 0);
                }
                return h;
            }
        }

        /// <summary>同一条告警只打印一次，避免每帧刷屏。</summary>
        private void WarnOnce(string message)
        {
            if (_warnings.Contains(message)) return;
            _warnings.Add(message);
            DebugLog.Warn(message);
        }

        private void OnUpdateOrderChanged(object sender, EventArgs e)
        {
            UpdateOrderChanged?.Invoke(sender, e);
        }
    }
}
