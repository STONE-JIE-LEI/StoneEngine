using System;
using System.Collections.Generic;
using StoneEngine.Animation;

namespace StoneEngine.Skeletal
{
    /// <summary>一条已触发事件（不可变值）：事件名=目标方法名，Time=事件关键帧时间（秒，≥0），值来自 EventData 默认参数。</summary>
    public readonly struct SkeletonEvent
    {
        public string Name { get; }
        /// <summary>事件关键帧的本地时间（秒，相对动画起点；≥0）。</summary>
        public double Time { get; }
        public int IntValue { get; }
        public float FloatValue { get; }
        public string StringValue { get; }
        /// <summary>唯一非默认字段对应的参数种类（全默认 → None）。</summary>
        public ScriptEventArgumentKind ArgumentKind { get; }
        /// <summary>装箱参数值（None → null）。</summary>
        public object? Argument { get; }

        public SkeletonEvent(EventData data, double time)
        {
            Name = data.Name; Time = time;
            IntValue = data.IntValue; FloatValue = data.FloatValue; StringValue = data.StringValue;
            ArgumentKind = data.ArgumentKind; Argument = data.Argument;
        }

        /// <summary>按 25A §4.5 转为 Core AnimationEvent：Name=事件名，kind/argument=唯一非默认字段；三默认 → None/null。</summary>
        public AnimationEvent ToAnimationEvent()
            => new AnimationEvent((float)Time, Name, ArgumentKind, Argument);

        public override string ToString() => Name + "@" + Time.ToString("0.###") + "s";
    }

    /// <summary>事件队列（每 SkeletalAnimationState 一份）：Update 入队，由组件在 Update 末尾 drain。</summary>
    public sealed class SkeletonEventQueue
    {
        private readonly List<SkeletonEvent> _events = new List<SkeletonEvent>();

        public int Count => _events.Count;
        public SkeletonEvent this[int index] => _events[index];
        public IReadOnlyList<SkeletonEvent> Events => _events;

        internal void Enqueue(in SkeletonEvent evt) => _events.Add(evt);

        /// <summary>清空队列（drain 完成后调用）。</summary>
        public void Clear() => _events.Clear();

        /// <summary>拷贝出当前队列（诊断/测试用；热路径请直接遍历 + Clear）。</summary>
        public SkeletonEvent[] ToArray() => _events.ToArray();
    }
}
