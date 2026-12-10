using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Components;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;
using System.Text;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 轨道播放器：运行时驱动多个属性轨道与事件轨道（挂在节点上，由 NodeTree 按节点 TimeScale 自动驱动）。
    /// 时间控制：Play/Stop/Pause/Resume/Seek/Rewind + <see cref="PlaybackSpeed"/>（负值即倒放，绝对值即变速）。
    /// 多轨道协同：任意数量的 <see cref="ITrackBinding"/>（各自独立轨道/回绕模式）共同驱动同一对象；
    /// 事件轨道 <see cref="Events"/> 在特定时间触发回调。
    /// 关注点分离：播放器只管时间推进与分发，"算什么值"在 <see cref="Track{T}>"，"值给谁"在绑定委托。
    /// <para>
    /// <b>两种轨道来源（可同时使用）</b>：
    /// <list type="number">
    /// <item><b>自带轨道</b> <see cref="Tracks"/>：在检查器里直接创建轨道、选目标节点、选属性、编辑关键帧，
    /// 随场景资产保存，不依赖外部文件；目标节点可跨节点（<see cref="TrackSpec.TargetNodePath"/>）。</item>
    /// <item><b>外部剪辑</b> <see cref="ClipName"/>：引用一个 <c>.anim</c>，只取其中的属性轨道（帧序列不参与），
    /// 目标固定为播放器所在节点。</item>
    /// </list>
    /// 节点上若有 <see cref="Animator"/>，Animator 独占该播放器（由它驱动 .anim 的轨道），本组件不再自行装载。
    /// 编辑器检查器可通过 <c>[SceneMethod]</c> 按钮直接播放/暂停/停止。
    /// </para>
    /// </summary>
    public sealed class TrackPlayer : Component, IUpdatableSettings, IUpdatableDriver
    {
        private readonly List<ITrackBinding> _bindings = new List<ITrackBinding>();
        private readonly List<string> _warnings = new List<string>();
        private List<TrackSpec> _tracks = new List<TrackSpec>();
        private AnimClipDefinition? _clipDefinition;
        private string? _loadedClipName;
        private long _tracksSignature = -1;
        private float _time;
        private bool _isPlaying;
        private bool _paused;
        private bool _finished;
        private bool _completedFired;
        private bool _autoStarted;
        private float _playbackSpeed = 1f;
        private int _updateOrder;

        /// <summary>
        /// <b>组件自带轨道</b>（检查器「轨道」区创建/编辑）：每条轨道可选目标节点、属性与关键帧。
        /// 随场景资产保存；<see cref="ClipName"/> 仍可作为外部剪辑来源，两者会同时生效。
        /// </summary>
        [SceneProperty(Category = "Track", Label = "轨道列表", Order = 9)]
        public List<TrackSpec> Tracks
        {
            get { return _tracks; }
            set { _tracks = value ?? new List<TrackSpec>(); }
        }

        /// <summary>
        /// 轨道剪辑资源名（<c>.anim</c>，Content 相对名去扩展名；与 <see cref="Animator.ClipName"/> 同款）。
        /// <para>
        /// 装载时只物化剪辑里的属性轨道（<see cref="AnimClipDefinition.Tracks"/>），帧序列不参与；
        /// 节点上若有 <see cref="Animator"/>，则 Animator 独占本播放器，本字段被忽略（避免双时间轴）。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Track", Label = "外部剪辑（可选）", Order = 10, AssetType = ScenePropertyAssetType.Animation)]
        public string? ClipName { get; set; }

        /// <summary>进入运行后是否自动播放（自带轨道或外部剪辑，默认 true）。</summary>
        [SceneProperty(Category = "Track", Label = "自动播放", Order = 11)]
        public bool AutoPlay { get; set; } = true;

        /// <summary>
        /// 播到最长轨道末端后是否回卷重播（默认 false）。
        /// <para>与单条轨道的 <see cref="TrackWrapMode"/> 独立：轨道自身负责循环采样，本开关负责"播放器时间轴"是否继续。</para>
        /// </summary>
        [SceneProperty(Category = "Track", Label = "循环", Order = 12)]
        public bool Loop { get; set; }

        /// <summary>播放速度倍率（1=原速，0.5=半速，2=双倍速，负值=倒放）。默认 1。</summary>
        [SceneProperty(Category = "Track", Label = "播放速度", Step = 0.1f, Order = 13)]
        public float PlaybackSpeed
        {
            get { return _playbackSpeed; }
            set { _playbackSpeed = value; }
        }

        /// <summary>是否暂停（与 <see cref="Component.Enabled"/> 独立：Enabled=false 整体停更，Paused 只冻结本播放器）。</summary>
        [SceneProperty(Category = "Track", Label = "暂停播放", Order = 14)]
        public bool Paused
        {
            get { return _paused; }
            set { _paused = value; }
        }

        /// <summary>是否正在播放（暂停 / 已播完均为 false）。</summary>
        public bool IsPlaying { get { return _isPlaying && !_paused; } }

        /// <summary>是否处于暂停态。</summary>
        public bool IsPaused { get { return _paused; } }

        /// <summary>是否已自然播放到末端（<see cref="Play"/>/<see cref="Seek"/> 会复位）。</summary>
        public bool IsFinished { get { return _finished; } }

        /// <summary>当前绑定数量（外部剪辑 + 自带轨道；可用于检查器/诊断）。</summary>
        public int BindingCount { get { return _bindings.Count; } }

        /// <summary>最近一次成功装载的剪辑名（未装载为 null；供绑定器判断是否需要重复装载）。</summary>
        public string? LoadedClipName { get { return _loadedClipName; } }

        /// <summary>最近一次成功装载的外部剪辑定义（未装载为 null；供编辑器预览按时间采样）。</summary>
        public AnimClipDefinition? LoadedClipDefinition { get { return _clipDefinition; } }

        /// <summary>
        /// 剪辑专属轨道是否已占用某目标属性（目标固定为播放器所在节点）。
        /// 普通轨道若指向同一节点同一属性，会被视为与剪辑冲突（运行时会跳过，避免双绑定互相覆盖）。
        /// </summary>
        public bool IsClipTargetOccupied(TrackTarget target)
        {
            if (_clipDefinition == null) return false;
            for (int i = 0; i < _clipDefinition.Tracks.Count; i++)
            {
                if (_clipDefinition.Tracks[i].Target == target) return true;
            }
            return false;
        }

        /// <summary>当前播放时间（秒；未按轨道 WrapMode 归一，归一在轨道求值内部完成）。</summary>
        public float Time { get { return _time; } }

        /// <summary>事件轨道（可空；通过 <see cref="EventTrack.AddEvent(float, Action?, string?, object?)"/> 注册回调）。</summary>
        public EventTrack? Events { get; set; }

        /// <summary>全部绑定轨道的最大时长（秒）。</summary>
        [SceneProperty(Category = "Track", Label = "轨道最大时长（秒）")]
        public float Duration
        {
            get
            {
                float d = Events?.Duration ?? 0f;
                for (int i = 0; i < _bindings.Count; i++)
                {
                    float bd = _bindings[i].Duration;
                    if (bd > d) d = bd;
                }
                return d;
            }
        }

        /// <summary>
        /// 播放到最长轨道末端时触发：<see cref="Loop"/> = false 时随后停住（<see cref="IsFinished"/> = true），
        /// 为 true 时每回卷一轮触发一次；<see cref="Play"/>/<see cref="Seek"/> 会复位完成标记。
        /// </summary>
        public event Action<TrackPlayer>? Completed;

        /// <summary>
        /// 添加属性绑定：轨道求值结果经 <paramref name="apply"/> 写入目标属性。
        /// 这是"多轨道协同"的入口——对同一节点可添加任意多条互不干扰的绑定。
        /// </summary>
        /// <typeparam name="T">值类型。</typeparam>
        /// <param name="track">属性轨道。</param>
        /// <param name="apply">应用委托（如 v => transform.SetPosition2D(v)）。</param>
        /// <returns>创建的绑定（可用于移除）。</returns>
        public TrackBinding<T> AddBinding<T>(Track<T> track, Action<T> apply)
        {
            var binding = new TrackBinding<T>(track, apply);
            _bindings.Add(binding);
            return binding;
        }

        /// <summary>添加已构造的绑定（与 <see cref="TrackBinders"/> 预置绑定配合）。</summary>
        /// <param name="binding">绑定。</param>
        public void AddBinding(ITrackBinding binding)
        {
            _bindings.Add(binding);
        }

        /// <summary>移除绑定。</summary>
        /// <param name="binding">绑定。</param>
        /// <returns>是否移除成功。</returns>
        public bool RemoveBinding(ITrackBinding binding)
        {
            return _bindings.Remove(binding);
        }

        /// <summary>清空全部绑定。</summary>
        public void ClearBindings()
        {
            _bindings.Clear();
        }

        /// <summary>
        /// 装载一个 <c>.anim</c> 定义里的**属性轨道**（帧序列不参与）；会按
        /// 「外部剪辑 + 自带轨道」重建全部绑定。目标组件缺失只告警跳过，不抛。
        /// </summary>
        /// <param name="definition">已解析的剪辑定义（<see cref="AnimClipDefinition.Tracks"/> 为数据源）。</param>
        /// <param name="warnings">告警收集器（可空）。</param>
        /// <returns>成功绑定的轨道总数。</returns>
        public int LoadClip(AnimClipDefinition? definition, List<string>? warnings = null)
        {
            if (definition == null) return 0;
            _clipDefinition = definition;
            _loadedClipName = ClipName;
            RebuildBindings(warnings);
            _tracksSignature = ComputeTracksSignature();
            Seek(0f);
            _finished = false;

            if (AutoPlay)
            {
                // 尊重场景里已作者的 Paused（自动装载不应把"启动即暂停"覆盖掉）
                bool startPaused = _paused;
                StartPlayback();
                _paused = startPaused;
            }
            else
            {
                _isPlaying = false;
                _paused = false;
            }

            return _bindings.Count;
        }

        /// <summary>
        /// 按 <see cref="ClipName"/> 重新从资源管理器装载轨道（编辑器「重新装载」按钮 / 修改 ClipName 后手动刷新）。
        /// 未注册资源管理器或资源缺失时只记录告警，不抛。
        /// </summary>
        [SceneMethod(Label = "重新装载", Order = 5, Description = "按「轨道剪辑」重新解析 .anim 并重建绑定（自带轨道不受影响）")]
        public void ReloadClip()
        {
            _loadedClipName = null;
            _clipDefinition = null;
            EnsureClipLoaded(force: true);
        }

        /// <summary>
        /// 惰性装载：<see cref="ClipName"/> 非空且尚未装载过时，从 <see cref="IResourceManager"/> 读字节并解析。
        /// 每帧只做一次字符串比较；节点上有 <see cref="Animator"/> 时直接跳过（Animator 独占本播放器）。
        /// </summary>
        private void EnsureClipLoaded(bool force = false)
        {
            if (string.IsNullOrEmpty(ClipName))
            {
                // 只清理由 ClipName 装载的剪辑；直接 LoadClip(definition) 的调用（ClipName 为空）
                // 必须保留定义，否则 Play() 的惰性检查会把刚装载的轨道清掉。
                if (_loadedClipName != null)
                {
                    _clipDefinition = null;
                    _loadedClipName = null;
                    RebuildBindings(_warnings);
                    _tracksSignature = ComputeTracksSignature();
                    if (Duration <= 0f)
                    {
                        _isPlaying = false;
                        _finished = true;
                    }
                }
                return;
            }

            if (!force && string.Equals(_loadedClipName, ClipName, StringComparison.Ordinal)) return;

            var node = MountNode;
            if (node == null) return;
            if (node.GetComponent<Animator>() != null) return; // Animator 掌控时间轴，禁止第二条

            var rm = EngineGame.Instance?.GetService<IResourceManager>();
            if (rm == null) return;

            try
            {
                byte[] bytes = rm.Load<byte[]>(ClipName);
                var definition = AnimClipDefinition.LoadFromJson(Encoding.UTF8.GetString(bytes), ClipName, _warnings);
                if (definition == null)
                {
                    WarnOnce($"[TrackPlayer] 轨道剪辑《{ClipName}》解析失败，未装载。");
                    return;
                }
                LoadClip(definition, _warnings);
            }
            catch (Exception ex)
            {
                WarnOnce($"[TrackPlayer] 轨道剪辑《{ClipName}》装载失败：{ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// 按内容指纹检查 <see cref="Tracks"/> 是否被编辑过；变了就重建绑定并按当前时间重新采样。
        /// 编辑器改一条轨道后下一帧即可看到效果（播放中也不会断）。
        /// </summary>
        private void EnsureTracksLoaded(bool force = false)
        {
            var node = MountNode;
            if (node == null) return;
            if (node.GetComponent<Animator>() != null) return;

            long signature = ComputeTracksSignature();
            if (!force && signature == _tracksSignature) return;
            _tracksSignature = signature;

            RebuildBindings(_warnings);
            float clamped = Math.Min(Math.Max(0f, _time), Duration);
            Seek(clamped);
        }

        /// <summary>
        /// 重建全部绑定：外部剪辑的轨道（目标=本节点）+ 自带轨道（目标=解析后的节点）。
        /// 调用方负责设置 <see cref="AnimClipDefinition"/> 与指纹。
        /// </summary>
        private void RebuildBindings(List<string>? warnings)
        {
            ClearBindings();
            var node = MountNode;
            if (node == null) return;

            if (_clipDefinition != null)
                _clipDefinition.BuildTracksInto(node, this, warnings);

            var clipOccupied = new HashSet<TrackTarget>();
            if (_clipDefinition != null)
            {
                for (int i = 0; i < _clipDefinition.Tracks.Count; i++)
                    clipOccupied.Add(_clipDefinition.Tracks[i].Target);
            }

            for (int i = 0; i < _tracks.Count; i++)
            {
                var spec = _tracks[i];
                if (spec == null || !spec.Enabled) continue;
                if (spec.Keyframes == null || spec.Keyframes.Count == 0) continue;

                var targetNode = ResolveTrackTargetNode(spec);
                if (targetNode == null)
                {
                    WarnOnce($"[TrackPlayer] 轨道「{spec.Name}」的目标节点" +
                             $"「{(string.IsNullOrEmpty(spec.TargetNodePath) ? spec.TargetNodeGuid : spec.TargetNodePath)}」不存在，已跳过。");
                    continue;
                }

                // 剪辑专属轨道已占用该属性 ⇒ 普通轨道不再绑定（否则两条轨道会在同一帧互相覆盖，
                // 表现为"移动普通轨道，画面/另一条轨道跟着动"）。UI 侧也会把该目标标为不可选。
                if (ReferenceEquals(targetNode, node) && clipOccupied.Contains(spec.Target))
                {
                    WarnOnce($"[TrackPlayer] 普通轨道「{spec.Name}」的目标 {TrackTargetInfo.LabelOf(spec.Target)} " +
                             $"已被剪辑《{ClipName}》占用，已跳过该普通轨道。");
                    continue;
                }

                var definition = spec.BuildDefinition();
                TrackBindingFactory.Bind(targetNode, this, definition, warnings);
            }
        }

        /// <summary>
        /// 解析轨道目标节点：优先按 <see cref="TrackSpec.TargetNodeGuid"/>（抗改名/重挂），
        /// 找不到再按 <see cref="TrackSpec.TargetNodePath"/> 逐段解析；空路径 = 播放器自身。
        /// </summary>
        public Node? ResolveTrackTargetNode(TrackSpec spec)
        {
            if (spec == null) return null;

            if (!string.IsNullOrWhiteSpace(spec.TargetNodeGuid)
                && Guid.TryParse(spec.TargetNodeGuid, out Guid guid))
            {
                var byGuid = FindNodeByGuid(MountNode?.GetRoot(), guid);
                if (byGuid != null) return byGuid;
            }

            return ResolveTargetNode(spec.TargetNodePath);
        }

        /// <summary>深度优先按 Guid 查找（场景树规模通常很小；只在重建绑定时调用）。</summary>
        private static Node? FindNodeByGuid(Node? root, Guid guid)
        {
            if (root == null) return null;
            if (root.Guid == guid) return root;
            foreach (var child in root.Children)
            {
                var found = FindNodeByGuid(child, guid);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>
        /// 场景路径解析：空 = 播放器所在节点；否则从<b>场景根</b>开始按 <c>/</c> 逐段找子节点。
        /// 支持 <c>.</c>（当前）与 <c>..</c>（父级），便于编辑器生成相对路径。
        /// </summary>
        private Node? ResolveTargetNode(string? path)
        {
            var own = MountNode;
            if (own == null) return null;
            if (string.IsNullOrWhiteSpace(path)) return own;

            Node current = own.GetRoot();
            string[] segments = path.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i].Trim();
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..")
                {
                    current = current.Parent ?? current;
                    continue;
                }

                // 兼容“路径第一段就是根名”的写法（Node.GetPath 对子节点会带根名）
                if (ReferenceEquals(current, own.GetRoot()) && current.Name == seg)
                    continue;

                Node? next = null;
                foreach (var child in current.Children)
                {
                    if (string.Equals(child.Name, seg, StringComparison.Ordinal))
                    {
                        next = child;
                        break;
                    }
                }
                if (next == null) return null;
                current = next;
            }
            return current;
        }

        /// <summary>轨道列表内容指纹（含关键帧），用于检测检查器编辑。</summary>
        private long ComputeTracksSignature()
        {
            unchecked
            {
                long h = 1469598103934665603L;
                void Mix(long v)
                {
                    h ^= v;
                    h *= 1099511628211L;
                }

                Mix(_tracks.Count);
                for (int i = 0; i < _tracks.Count; i++)
                {
                    var t = _tracks[i];
                    if (t == null) { Mix(-1); continue; }
                    Mix(t.Enabled ? 1 : 0);
                    Mix((int)t.Target);
                    Mix((int)t.WrapMode);
                    Mix((t.TargetNodePath ?? string.Empty).GetHashCode());
                    Mix((t.TargetNodeGuid ?? string.Empty).GetHashCode());
                    Mix(t.Keyframes?.Count ?? 0);
                    if (t.Keyframes == null) continue;
                    for (int k = 0; k < t.Keyframes.Count; k++)
                    {
                        var kf = t.Keyframes[k];
                        if (kf == null) { Mix(-1); continue; }
                        Mix(BitConverter.SingleToInt32Bits(kf.Time));
                        Mix(BitConverter.SingleToInt32Bits(kf.X));
                        Mix(BitConverter.SingleToInt32Bits(kf.Y));
                        Mix(BitConverter.SingleToInt32Bits(kf.Z));
                        Mix(BitConverter.SingleToInt32Bits(kf.W));
                        Mix((int)kf.Ease);
                    }
                }
                return h;
            }
        }

        /// <summary>开始播放（不重建绑定、不重置时间；供 LoadClip / Play 共用）。</summary>
        private void StartPlayback()
        {
            if (HasAnimatorOwner)
            {
                WarnOnce("[TrackPlayer] 节点上有 Animator，时间轴由 Animator 独占，忽略本组件的播放请求。");
                return;
            }
            _autoStarted = true;
            _isPlaying = true;
            _paused = false;
            _finished = false;
        }

        /// <summary>节点上是否有 Animator（有则时间轴归 Animator，本组件不得自播）。</summary>
        private bool HasAnimatorOwner => MountNode?.GetComponent<Animator>() != null;

        /// <summary>从头开始播放（重建自带轨道、复位时间与事件标记）。</summary>
        [SceneMethod(Label = "播放", Order = 10, Description = "从 0 秒开始播放外部剪辑与自带轨道")]
        public void Play()
        {
            EnsureClipLoaded();
            EnsureTracksLoaded(force: true);
            Seek(0f);
            StartPlayback();
        }

        /// <summary>停止播放并回到起点（复位事件标记，不触发 Completed）。</summary>
        [SceneMethod(Label = "停止", Order = 30, Description = "停止播放并把时间复位到 0（不触发 Completed）")]
        public void Stop()
        {
            _autoStarted = true;
            _isPlaying = false;
            _paused = false;
            _finished = false;
            Seek(0f);
        }

        /// <summary>暂停（保留当前时间，<see cref="Resume"/> 继续）。</summary>
        [SceneMethod(Label = "暂停", Order = 20, Description = "冻结时间推进，保留当前轨道采样结果")]
        public void Pause()
        {
            if (_isPlaying) _paused = true;
        }

        /// <summary>从暂停处继续。</summary>
        [SceneMethod(Label = "继续", Order = 21, Description = "从暂停处继续推进")]
        public void Resume()
        {
            _paused = false;
        }

        /// <summary>跳转到任意时刻（同步事件轨道的已触发状态；不改变播放状态）。</summary>
        /// <param name="time">目标时间（秒）。</param>
        public void Seek(float time)
        {
            _time = time;
            _completedFired = false;
            _finished = false;
            Events?.Seek(time);
            ApplyAll();
        }

        /// <summary>倒带到起点。</summary>
        [SceneMethod(Label = "回到开头", Order = 31, Description = "把时间跳回 0 秒并立即按该时刻采样（不改变播放状态）")]
        public void Rewind()
        {
            Seek(0f);
        }

        /// <summary>立即按当前时间求值并应用全部绑定（用于 Seek 后、暂停时手动刷新）。</summary>
        public void ApplyAll()
        {
            for (int i = 0; i < _bindings.Count; i++)
                _bindings[i].Apply(_time);
        }

        /// <summary>
        /// 引擎每帧调用：惰性装载外部剪辑 / 自带轨道 → 推进时间 → 驱动事件轨道 → 应用全部绑定
        /// （GameTime 已按节点 TimeScale 缩放）。播到末端时：<see cref="Loop"/> 为 false 则停住并触发
        /// <see cref="Completed"/>，为 true 则回卷继续（每跨一个末端触发一次）。
        /// </summary>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled) return;

            EnsureClipLoaded();
            EnsureTracksLoaded();

            if (!_autoStarted && AutoPlay && !HasAnimatorOwner && HasAnyTrack)
                StartPlayback();

            if (!_isPlaying || _paused) return;

            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds * _playbackSpeed;
            if (dt == 0f) return;

            float prev = _time;
            _time = prev + dt;
            Events?.Advance(prev, _time);
            ApplyAll();

            float duration = Duration;
            if (duration <= 0f) return;

            // 正向到 duration / 倒放到 0 即视为到达末端（duration 运行期变化也不会漏判）
            bool reachedEnd = dt > 0f ? _time >= duration : _time <= 0f;
            if (!reachedEnd) return;

            if (Loop)
            {
                // 时间轴回卷到 [0, duration)：轨道/事件轨道按各自 WrapMode 采样，
                // 播放器只负责每轮末端通知与保持时间精度。
                _time %= duration;
                if (_time < 0f) _time += duration;
                Completed?.Invoke(this);
                return;
            }

            _time = dt > 0f ? duration : 0f;
            ApplyAll();
            _isPlaying = false;
            _finished = true;
            if (!_completedFired)
            {
                _completedFired = true;
                Completed?.Invoke(this);
            }
        }

        /// <summary>是否存在可播放的轨道（外部剪辑或自带轨道）。</summary>
        private bool HasAnyTrack
        {
            get
            {
                if (_clipDefinition != null && _clipDefinition.Tracks.Count > 0) return true;
                for (int i = 0; i < _tracks.Count; i++)
                {
                    var t = _tracks[i];
                    if (t != null && t.Enabled && t.Keyframes != null && t.Keyframes.Count > 0) return true;
                }
                return false;
            }
        }

        /// <summary>同一条告警只打印一次，避免每帧刷屏。</summary>
        private void WarnOnce(string message)
        {
            if (_warnings.Contains(message)) return;
            _warnings.Add(message);
            DebugLog.Warn(message);
        }

        public int UpdateOrder
        {
            get { return _updateOrder; }
            set
            {
                if (_updateOrder == value) return;
                _updateOrder = value;
                UpdateOrderChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>Update 顺序变更事件（满足 IUpdatableSettings, IUpdatableDriver 接口）。</summary>
        public event EventHandler<EventArgs>? UpdateOrderChanged;
    }
}
