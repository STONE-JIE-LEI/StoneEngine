using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace StoneEngine.Particles
{
    /// <summary>颜色渐变关键帧：归一化时间（0~1，对应生命起止）与颜色。</summary>
    public struct ParticleGradientKey
    {
        /// <summary>归一化时间（0 = 生命起点，1 = 生命终点）。</summary>
        public float Time;

        /// <summary>该时间点对应的颜色。</summary>
        public Color Color;

        /// <param name="time">归一化时间，会被裁剪到 0~1。</param>
        /// <param name="color">颜色。</param>
        public ParticleGradientKey(float time, Color color)
        {
            Time = time;
            Color = color;
        }
    }

    /// <summary>
    /// 粒子生命周期颜色渐变：按归一化生命进度（0~1）取色。
    /// 纯数据（无委托、无引擎对象引用），可被二进制序列化直接落盘。
    /// 关键帧少于 2 个时视为未启用，发射器回退到「起止颜色线性插值」。
    /// </summary>
    public sealed class ParticleGradient
    {
        private readonly List<ParticleGradientKey> _keys = new List<ParticleGradientKey>();
        private System.Collections.ObjectModel.ReadOnlyCollection<ParticleGradientKey>? _keysView;

        /// <summary>
        /// 关键帧列表（<b>只读视图</b>，始终按 <see cref="ParticleGradientKey.Time"/> 升序维护）。
        /// <para>★ 2026-12-02（P1）：外部只能读；增走 <see cref="AddKey"/>，删走 <see cref="RemoveKeyAt"/>，
        /// 清空走 <see cref="Clear"/>。</para>
        /// </summary>
        public IReadOnlyList<ParticleGradientKey> Keys => _keysView ??= _keys.AsReadOnly();

        /// <summary>内部高频采样用的原始列表（同程序集）。</summary>
        internal List<ParticleGradientKey> RawKeys => _keys;

        /// <summary>关键帧数量。</summary>
        [JsonIgnore]
        public int Count => _keys.Count;

        /// <summary>是否为空渐变。</summary>
        [JsonIgnore]
        public bool IsEmpty => _keys.Count == 0;

        /// <summary>是否启用（至少需要 2 个关键帧才能构成渐变）。</summary>
        [JsonIgnore]
        public bool Enabled => _keys.Count >= 2;

        /// <summary>追加关键帧（按时间升序插入）。</summary>
        /// <param name="time">归一化时间，会被裁剪到 0~1。</param>
        /// <param name="color">颜色。</param>
        /// <returns>本渐变（链式）。</returns>
        public ParticleGradient AddKey(float time, Color color)
        {
            var key = new ParticleGradientKey(Math.Clamp(time, 0f, 1f), color);
            int i = 0;
            while (i < _keys.Count && _keys[i].Time <= key.Time) i++;
            _keys.Insert(i, key);
            return this;
        }

        /// <summary>移除全部关键帧（退化为未启用）。</summary>
        /// <returns>本渐变（链式）。</returns>
        public ParticleGradient Clear()
        {
            _keys.Clear();
            return this;
        }

        /// <summary>按下标移除一个关键帧（越界忽略）。</summary>
        /// <param name="index">关键帧下标。</param>
        /// <returns>本渐变（链式）。</returns>
        public ParticleGradient RemoveKeyAt(int index)
        {
            if (index >= 0 && index < _keys.Count) _keys.RemoveAt(index);
            return this;
        }

        /// <summary>按归一化生命进度取色；超出两端时钳制到端点色；未启用时返回 <see cref="Color.White"/>。</summary>
        /// <param name="t01">归一化生命进度（0~1）。</param>
        /// <returns>插值得到的颜色。</returns>
        public Color Evaluate(float t01)
        {
            int n = _keys.Count;
            if (n == 0) return Color.White;
            if (n == 1) return _keys[0].Color;
            if (t01 <= _keys[0].Time) return _keys[0].Color;
            if (t01 >= _keys[n - 1].Time) return _keys[n - 1].Color;

            int hi = 1;
            while (hi < n - 1 && _keys[hi].Time < t01) hi++;

            ParticleGradientKey a = _keys[hi - 1];
            ParticleGradientKey b = _keys[hi];
            float span = b.Time - a.Time;
            float k = span > 0f ? (t01 - a.Time) / span : 0f;
            return LerpColor(a.Color, b.Color, k);
        }

        /// <summary>创建两端渐变（起点 <paramref name="from"/> → 终点 <paramref name="to"/>）。</summary>
        /// <param name="from">起点颜色（t=0）。</param>
        /// <param name="to">终点颜色（t=1）。</param>
        /// <returns>新渐变。</returns>
        public static ParticleGradient Fade(Color from, Color to)
        {
            return new ParticleGradient().AddKey(0f, from).AddKey(1f, to);
        }

        private static Color LerpColor(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            return new Color(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t),
                (int)Math.Round(a.A + (b.A - a.A) * t));
        }
    }
}
