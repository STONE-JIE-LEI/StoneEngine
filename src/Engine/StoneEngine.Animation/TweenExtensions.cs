using Microsoft.Xna.Framework;
using StoneEngine.Nodes;
using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 为 <see cref="Node"/> 提供的 Tween 便捷扩展。所有方法都会自动 GetOrAdd 节点上的
    /// <see cref="TweenComponent"/>，并把创建的补间加入其中，使其随节点 TimeScale 自动驱动。
    /// 返回的补间对象可继续订阅 <see cref="ITween.Completed"/> / <see cref="Tween{T}.Updated"/> 或链式调用。
    /// </summary>
    public static class TweenExtensions
    {
        /// <summary>获取或创建节点上的唯一 <see cref="TweenComponent"/>。</summary>
        public static TweenComponent GetOrAddTweenComponent(this Node node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            var tc = node.GetComponent<TweenComponent>();
            if (tc == null) tc = node.AddComponent<TweenComponent>();
            return tc;
        }

        /// <summary>
        /// 对任意属性创建补间（最通用入口）。起点在播放时从 <paramref name="getter"/> 读取。
        /// </summary>
        /// <typeparam name="T">值类型。</typeparam>
        /// <param name="node">目标节点。</param>
        /// <param name="getter">读取当前值。</param>
        /// <param name="setter">写入插值结果。</param>
        /// <param name="to">终点值。</param>
        /// <param name="duration">时长（秒）。</param>
        /// <param name="ease">缓动类型。</param>
        /// <param name="lerp">插值策略（省略用内置）。</param>
        /// <param name="delay">启动延时（秒）。</param>
        /// <param name="loop">循环模式。</param>
        /// <param name="repeat">重复次数（-1 无限）。</param>
        /// <returns>已加入节点驱动的 Tween。</returns>
        public static Tween<T> TweenValue<T>(this Node node, Func<T> getter, Action<T> setter, T to, float duration,
            EaseType ease = EaseType.Linear, ILerp<T>? lerp = null, float delay = 0f,
            TweenLoopMode loop = TweenLoopMode.None, int repeat = -1)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            var tc = node.GetOrAddTweenComponent();
            var t = Tween.To(getter, setter, to, duration, ease, lerp);
            t.Delay = delay;
            t.LoopMode = loop;
            t.RepeatCount = repeat;
            tc.Add(t);
            return t;
        }

        /// <summary>补间节点本地坐标 Position（Vector3）。</summary>
        public static Tween<Vector3> TweenPosition(this Node node, Vector3 to, float duration,
            EaseType ease = EaseType.Linear, float delay = 0f, TweenLoopMode loop = TweenLoopMode.None, int repeat = -1)
            => node.TweenValue(() => node.Transform.Position, p => node.Transform.Position = p, to, duration, ease, Lerpers.Vector3, delay, loop, repeat);

        /// <summary>补间节点 2D 位置（Vector2，写入 Transform.Position 的 X/Y）。</summary>
        public static Tween<Vector2> TweenPosition2D(this Node node, Vector2 to, float duration,
            EaseType ease = EaseType.Linear, float delay = 0f, TweenLoopMode loop = TweenLoopMode.None, int repeat = -1)
            => node.TweenValue(() => node.Transform.GetPosition2D(), p => node.Transform.SetPosition2D(p), to, duration, ease, Lerpers.Vector2, delay, loop, repeat);

        /// <summary>补间节点本地缩放 Scale（Vector3）。</summary>
        public static Tween<Vector3> TweenScale(this Node node, Vector3 to, float duration,
            EaseType ease = EaseType.Linear, float delay = 0f, TweenLoopMode loop = TweenLoopMode.None, int repeat = -1)
            => node.TweenValue(() => node.Transform.Scale, s => node.Transform.Scale = s, to, duration, ease, Lerpers.Vector3, delay, loop, repeat);

        /// <summary>补间节点 2D 缩放（Vector2，写入 Transform.Scale 的 X/Y）。</summary>
        public static Tween<Vector2> TweenScale2D(this Node node, Vector2 to, float duration,
            EaseType ease = EaseType.Linear, float delay = 0f, TweenLoopMode loop = TweenLoopMode.None, int repeat = -1)
            => node.TweenValue(() => node.Transform.GetScale2D(), s => node.Transform.SetScale2D(s), to, duration, ease, Lerpers.Vector2, delay, loop, repeat);

        /// <summary>补间节点旋转（Quaternion，球面插值 Slerp）。</summary>
        public static Tween<Quaternion> TweenRotation(this Node node, Quaternion to, float duration,
            EaseType ease = EaseType.Linear, float delay = 0f, TweenLoopMode loop = TweenLoopMode.None, int repeat = -1)
            => node.TweenValue(() => node.Transform.Rotation, q => node.Transform.Rotation = q, to, duration, ease, Lerpers.Quaternion, delay, loop, repeat);

        /// <summary>补间节点 2D 旋转（弧度，绕 Z 轴）。</summary>
        public static Tween<float> TweenRotation2D(this Node node, float toRadians, float duration,
            EaseType ease = EaseType.Linear, float delay = 0f, TweenLoopMode loop = TweenLoopMode.None, int repeat = -1)
            => node.TweenValue(() => node.Transform.GetRotation2D(), r => node.Transform.SetRotation2D(r), toRadians, duration, ease, Lerpers.Float, delay, loop, repeat);

        /// <summary>
        /// 延时回调：经过 <paramref name="delay"/> 秒后执行 <paramref name="action"/>。
        /// 返回一个 ITween，可订阅其 <see cref="ITween.Completed"/> 或手动驱动。
        /// </summary>
        public static ITween DelayCall(this Node node, float delay, Action action)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            var tc = node.GetOrAddTweenComponent();
            var t = Tween.DelayedCall(delay, action);
            tc.Add(t);
            return t;
        }

        /// <summary>清除节点上所有补间（停止并移除）。</summary>
        public static void KillTweens(this Node node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            node.GetComponent<TweenComponent>()?.Clear();
        }
    }
}
