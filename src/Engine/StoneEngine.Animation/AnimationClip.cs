using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 动画循环模式。
    /// </summary>
    public enum AnimationLoopMode
    {
        /// <summary>只播放一次，到达末尾后停止并保持最后一帧。</summary>
        Once,
        /// <summary>循环播放，到达末尾后从头开始。</summary>
        Loop,
        /// <summary>来回往复播放：正向到达末尾后反向播放，反向到达起点后再正向播放。</summary>
        PingPong,
        /// <summary>只播放一次，到达末尾后停止并保持最后一帧（与 Once 行为一致，语义上用于"钳制"场景）。</summary>
        ClampForever,
    }

    /// <summary>
    /// 单帧数据。一帧 = 一段源矩形（可选专属纹理）+ 显示时长（秒）。
    /// 该结构体为只读值类型，可在数组中高效存储与遍历。
    /// </summary>
    public readonly struct AnimationFrame
    {
        /// <summary>该帧在纹理中的源矩形。若为 null 表示使用纹理全幅。</summary>
        public readonly Rectangle? SourceRectangle;

        /// <summary>
        /// 该帧的专属纹理（可选）。
        /// 非 null 时优先使用；为 null 时使用 <see cref="AnimationClip.Texture"/>（图集模式）。
        /// </summary>
        public readonly Texture2D? Texture;

        /// <summary>该帧的显示时长（秒）。必须 &gt;= 0；为 0 时使用 Clip 的默认帧时长。</summary>
        public readonly float Duration;

        public AnimationFrame(Rectangle? sourceRectangle, float duration = 0f, Texture2D? texture = null)
        {
            if (duration < 0f)
                throw new ArgumentException($"Invalid frame duration '{duration}': duration must be >= 0.", nameof(duration));
            SourceRectangle = sourceRectangle;
            Texture = texture;
            Duration = duration;
        }

        /// <summary>基于源矩形构造一帧（图集模式，使用 Clip.Texture）。</summary>
        public static AnimationFrame FromSource(Rectangle sourceRectangle, float duration = 0f)
            => new AnimationFrame(sourceRectangle, duration);

        /// <summary>基于整张纹理构造一帧（序列帧模式，每帧一张独立纹理）。</summary>
        public static AnimationFrame FromTexture(Texture2D texture, float duration = 0f)
            => new AnimationFrame(null, duration, texture);

        public override string ToString()
            => $"Frame(src={SourceRectangle}, dur={Duration:F3}s, tex={(Texture == null ? "<clip>" : Texture.Name)})";
    }

    /// <summary>
    /// 动画事件：在 Clip 的指定时间点触发的命名事件。
    /// 用于在动画播放过程中触发音效、特效、逻辑回调等。
    /// <para>
    /// <see cref="Name"/> 语义为<b>目标方法名</b>（Unity 式：触发时在挂载节点上按名查找脚本方法）；
    /// <see cref="ArgumentKind"/> + <see cref="Argument"/> 为可编辑参数
    /// （Int/Float/String 携带值；Node/AnimationEvent 为运行时注入，Argument 为 null）。
    /// </para>
    /// </summary>
    public readonly struct AnimationEvent
    {
        /// <summary>事件触发的时间点（秒，相对 Clip 起点的绝对时间，不受循环模式影响）。</summary>
        public readonly float Time;

        /// <summary>事件名称 / 目标方法名，由调用方自行约定含义。</summary>
        public readonly string Name;

        /// <summary>可选用户数据，便于在事件回调中携带上下文（旧字段，语义不变）。</summary>
        public readonly object? Payload;

        /// <summary>参数种类（<see cref="ScriptEventArgumentKind.None"/> = 无参方法）。</summary>
        public readonly ScriptEventArgumentKind ArgumentKind;

        /// <summary>
        /// 参数值（Int → 装箱 int / Float → float / String → string；
        /// <b>Node 与 AnimationEvent 为运行时注入</b>，此处恒为 null）。
        /// </summary>
        public readonly object? Argument;

        public AnimationEvent(float time, string name, object? payload = null)
        {
            if (time < 0f)
                throw new ArgumentException($"Invalid event time '{time}': time must be >= 0.", nameof(time));
            Time = time;
            Name = name ?? string.Empty;
            Payload = payload;
            ArgumentKind = ScriptEventArgumentKind.None;
            Argument = null;
        }

        /// <summary>带参数种类的事件（.anim 数据层使用；向后兼容旧 ctor）。</summary>
        public AnimationEvent(float time, string name, ScriptEventArgumentKind kind, object? argument)
        {
            if (time < 0f)
                throw new ArgumentException($"Invalid event time '{time}': time must be >= 0.", nameof(time));
            Time = time;
            Name = name ?? string.Empty;
            Payload = null;
            ArgumentKind = kind;
            Argument = argument;
        }

        public override string ToString() => ArgumentKind == ScriptEventArgumentKind.None
            ? $"Event({Name}@{Time:F3}s)"
            : $"Event({Name}@{Time:F3}s, {ArgumentKind}={Argument})";
    }

    /// <summary>
    /// 动画剪辑：一组有序的帧 + 播放参数 + 事件列表。
    /// 该类为不可变数据容器：创建后帧序列与参数不可修改，便于多实例共享同一 Clip。
    /// </summary>
    public sealed class AnimationClip
    {
        private readonly AnimationFrame[] _frames;
        private readonly AnimationEvent[] _events;
        private readonly AnimTrackDefinition[] _tracks;
        private readonly float _totalDuration;

        /// <summary>剪辑名称（在 Animator 的剪辑库中作为唯一键）。</summary>
        public string Name { get; }

        /// <summary>
        /// 默认帧时长（秒）。当 <see cref="AnimationFrame.Duration"/> 为 0 时使用此值。
        /// 同时当 _frames 为空或所有帧 Duration 为 0 时，整个 Clip 的时长由此推导。
        /// </summary>
        public float DefaultFrameDuration { get; }

        /// <summary>循环模式。默认 <see cref="AnimationLoopMode.Loop"/>。</summary>
        public AnimationLoopMode LoopMode { get; }

        /// <summary>
        /// 共享纹理（图集模式）：当帧的 <see cref="AnimationFrame.Texture"/> 为 null 时使用。
        /// 序列帧模式下可为 null（每帧自带纹理）。
        /// </summary>
        public Texture2D? Texture { get; }

        /// <summary>帧数。</summary>
        public int FrameCount => _frames.Length;

        /// <summary>所有帧的只读视图。</summary>
        public IReadOnlyList<AnimationFrame> Frames => _frames;

        /// <summary>所有事件的只读视图（按 Time 升序排列）。</summary>
        public IReadOnlyList<AnimationEvent> Events => _events;

        /// <summary>
        /// <b>属性轨道</b>（Unity 式：与帧序列同处一个剪辑）。运行时由 Animator 经 TrackPlayer 驱动；
        /// 定义对象视为<b>只读</b>（Create 已拷贝列表，编辑不影响已装载剪辑）。
        /// </summary>
        public IReadOnlyList<AnimTrackDefinition> Tracks => _tracks;

        /// <summary>剪辑完整时长（秒），由帧时长累加得出。</summary>
        public float Duration => _totalDuration;

        /// <summary>
        /// clip 级默认播放速度（.anim 的 speed 字段；≤0 归一为 1）。
        /// <b>双源约定</b>：挂状态机时 <c>AnimationState.Speed</c> 每帧显式覆盖本值；
        /// 未挂状态机时 <see cref="Animator.LoadClip"/> 把它写入 Player.PlaybackSpeed 作为默认速度。
        /// </summary>
        public float Speed { get; } = 1f;

        /// <summary>是否为空剪辑（无任何帧）。</summary>
        public bool IsEmpty => _frames.Length == 0;

        private AnimationClip(string name, AnimationFrame[] frames, AnimationEvent[] events,
            float defaultFrameDuration, AnimationLoopMode loopMode, Texture2D? texture, float speed,
            AnimTrackDefinition[] tracks)
        {
            Name = name;
            _frames = frames;
            _events = events;
            _tracks = tracks;
            DefaultFrameDuration = defaultFrameDuration;
            LoopMode = loopMode;
            Texture = texture;
            Speed = speed > 0f ? speed : 1f;

            // 预计算总时长：帧时长和 与 轨道最大时长 取较大者
            //   （轨道可长于帧序列——Unity 同语义；无轨道时轨道侧为 0，行为与旧版一致）
            float total = 0f;
            foreach (var f in _frames)
            {
                total += f.Duration > 0f ? f.Duration : defaultFrameDuration;
            }
            // 轨道可长于帧序列（Unity 同语义）：总时长取两者较大者
            foreach (var t in _tracks)
            {
                if (t.Duration > total) total = t.Duration;
            }
            _totalDuration = total;
        }

        /// <summary>获取指定索引处的帧。索引越界将抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
        public AnimationFrame GetFrame(int index)
        {
            if (index < 0 || index >= _frames.Length)
                throw new ArgumentOutOfRangeException(nameof(index), index, $"Frame index {index} out of range [0, {_frames.Length}).");
            return _frames[index];
        }

        /// <summary>尝试获取指定索引处的帧，越界返回 false。</summary>
        public bool TryGetFrame(int index, out AnimationFrame frame)
        {
            if (index < 0 || index >= _frames.Length)
            {
                frame = default;
                return false;
            }
            frame = _frames[index];
            return true;
        }

        /// <summary>获取指定索引处帧的有效显示时长（帧自身 > 0 用自身，否则用 Clip 默认值）。</summary>
        public float GetFrameDuration(int index)
        {
            var f = GetFrame(index);
            return f.Duration > 0f ? f.Duration : DefaultFrameDuration;
        }

        /// <summary>
        /// 创建一个 <see cref="AnimationClip"/>。
        /// </summary>
        /// <param name="name">剪辑名称。</param>
        /// <param name="frames">帧序列。会被拷贝到内部数组。</param>
        /// <param name="defaultFrameDuration">默认帧时长（秒）。当帧 Duration 为 0 时使用。默认 1/15 秒。</param>
        /// <param name="loopMode">循环模式。默认 Loop。</param>
        /// <param name="texture">共享纹理（图集模式可选）。</param>
        /// <param name="events">事件列表（可选）。会被排序后拷贝到内部数组。</param>
        public static AnimationClip Create(
            string name,
            IEnumerable<AnimationFrame> frames,
            float defaultFrameDuration = 1f / 15f,
            AnimationLoopMode loopMode = AnimationLoopMode.Loop,
            Texture2D? texture = null,
            IEnumerable<AnimationEvent>? events = null,
            float speed = 1f,
            IEnumerable<AnimTrackDefinition>? tracks = null)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (frames == null) throw new ArgumentNullException(nameof(frames));
            if (defaultFrameDuration <= 0f)
                throw new ArgumentException($"Invalid default frame duration '{defaultFrameDuration}': must be > 0.", nameof(defaultFrameDuration));

            var framesArray = new List<AnimationFrame>(frames).ToArray();
            var eventsArray = events == null
                ? Array.Empty<AnimationEvent>()
                : new List<AnimationEvent>(events).ToArray();

            // 事件按时间升序排序，便于二分查找与扫描
            Array.Sort(eventsArray, (a, b) => a.Time.CompareTo(b.Time));

            // 拷贝轨道列表：防止后续编辑定义污染已装载剪辑（运行期视为只读）
            var tracksArray = tracks == null
                ? Array.Empty<AnimTrackDefinition>()
                : new List<AnimTrackDefinition>(tracks).ToArray();
            return new AnimationClip(name, framesArray, eventsArray, defaultFrameDuration, loopMode, texture, speed, tracksArray);
        }

        /// <summary>基于网格切片的图集剪辑工厂：将一张大图按 frameWidth×frameHeight 网格切成多帧。</summary>
        /// <param name="name">剪辑名称。</param>
        /// <param name="texture">图集纹理。</param>
        /// <param name="frameWidth">每帧宽（像素）。</param>
        /// <param name="frameHeight">每帧高（像素）。</param>
        /// <param name="frameCount">要切取的帧数。0 或负数表示切满整张图。</param>
        /// <param name="defaultFrameDuration">默认帧时长（秒）。</param>
        /// <param name="loopMode">循环模式。</param>
        /// <param name="margin">帧之间的边距（像素，可选）。</param>
        /// <param name="offsetX">第一帧相对纹理左上角的 X 偏移（像素，可选）。</param>
        /// <param name="offsetY">第一帧相对纹理左上角的 Y 偏移（像素，可选）。</param>
        public static AnimationClip CreateFromAtlasGrid(
            string name,
            Texture2D texture,
            int frameWidth,
            int frameHeight,
            int frameCount = 0,
            float defaultFrameDuration = 1f / 15f,
            AnimationLoopMode loopMode = AnimationLoopMode.Loop,
            int margin = 0,
            int offsetX = 0,
            int offsetY = 0)
        {
            if (texture == null) throw new ArgumentNullException(nameof(texture));
            if (frameWidth <= 0) throw new ArgumentException("frameWidth must be > 0.", nameof(frameWidth));
            if (frameHeight <= 0) throw new ArgumentException("frameHeight must be > 0.", nameof(frameHeight));

            int cols = (texture.Width - offsetX + margin) / (frameWidth + margin);
            int rows = (texture.Height - offsetY + margin) / (frameHeight + margin);
            int total = cols * rows;
            if (frameCount <= 0 || frameCount > total) frameCount = total;

            var frames = new AnimationFrame[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                int col = i % cols;
                int row = i / cols;
                int x = offsetX + col * (frameWidth + margin);
                int y = offsetY + row * (frameHeight + margin);
                frames[i] = new AnimationFrame(new Rectangle(x, y, frameWidth, frameHeight));
            }

            return Create(name, frames, defaultFrameDuration, loopMode, texture);
        }

        /// <summary>基于独立纹理序列的剪辑工厂：每帧一张完整纹理。</summary>
        public static AnimationClip CreateFromTextures(
            string name,
            IEnumerable<Texture2D> textures,
            float defaultFrameDuration = 1f / 15f,
            AnimationLoopMode loopMode = AnimationLoopMode.Loop)
        {
            if (textures == null) throw new ArgumentNullException(nameof(textures));
            var frames = new List<AnimationFrame>();
            foreach (var tex in textures)
            {
                if (tex == null) continue;
                frames.Add(AnimationFrame.FromTexture(tex));
            }
            return Create(name, frames, defaultFrameDuration, loopMode, texture: null);
        }

        public override string ToString()
            => $"Clip('{Name}', frames={FrameCount}, dur={Duration:F3}s, loop={LoopMode})";
    }
}
