using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace StoneEngine.Particles
{
    /// <summary>曲线插值方式：相邻关键帧之间的取值方式。</summary>
    public enum ParticleCurveInterpolation
    {
        /// <summary>线性插值。</summary>
        Linear = 0,
        /// <summary>平滑插值（smoothstep，关键帧处导数为 0）。</summary>
        Smooth = 1,
    }

    /// <summary>标量曲线关键帧：归一化时间（0~1，对应生命起止）与曲线值。</summary>
    public struct ParticleCurveKey
    {
        /// <summary>归一化时间（0 = 生命起点，1 = 生命终点）。</summary>
        public float Time;

        /// <summary>该时间点对应的曲线值。</summary>
        public float Value;

        /// <param name="time">归一化时间（会被裁剪到 0~1）。</param>
        /// <param name="value">曲线值。</param>
        public ParticleCurveKey(float time, float value)
        {
            Time = time;
            Value = value;
        }
    }

    /// <summary>
    /// 粒子生命周期标量曲线：按归一化生命进度（0~1）取值，用于尺寸倍率、速度倍率、旋转偏移等调制。
    /// 纯数据（无委托、无引擎对象引用），可被二进制序列化直接落盘。
    /// </summary>
    public sealed class ParticleCurve
    {
        private readonly List<ParticleCurveKey> _keys = new List<ParticleCurveKey>();
        private System.Collections.ObjectModel.ReadOnlyCollection<ParticleCurveKey>? _keysView;

        /// <summary>
        /// 关键帧列表（<b>只读视图</b>，始终按 <see cref="ParticleCurveKey.Time"/> 升序维护）。
        /// <para>★ 2026-12-02（P1）：外部只能读；增走 <see cref="AddKey"/>，删走 <see cref="RemoveKeyAt"/>，
        /// 清空走 <see cref="Clear"/> —— 直接 <c>Keys.Clear()</c> 会绕过"按时间排序"的不变量。</para>
        /// </summary>
        public IReadOnlyList<ParticleCurveKey> Keys => _keysView ??= _keys.AsReadOnly();

        /// <summary>内部高频采样用的原始列表（同程序集；避免只读包装的每帧间接调用）。</summary>
        internal List<ParticleCurveKey> RawKeys => _keys;

        /// <summary>相邻关键帧之间的插值方式。</summary>
        public ParticleCurveInterpolation Interpolation { get; set; } = ParticleCurveInterpolation.Linear;

        /// <summary>关键帧数量。</summary>
        [JsonIgnore]
        public int Count => _keys.Count;

        /// <summary>是否为空曲线。空曲线的 <c>Evaluate</c> 恒返回 1，即不调制原值。</summary>
        [JsonIgnore]
        public bool IsEmpty => _keys.Count == 0;

        /// <summary>追加关键帧（按时间升序插入；同一时间点后插入者排在后面）。</summary>
        /// <param name="time">归一化时间，会被裁剪到 0~1。</param>
        /// <param name="value">曲线值。</param>
        /// <returns>本曲线（链式）。</returns>
        public ParticleCurve AddKey(float time, float value)
        {
            var key = new ParticleCurveKey(Math.Clamp(time, 0f, 1f), value);
            int i = 0;
            while (i < _keys.Count && _keys[i].Time <= key.Time) i++;
            _keys.Insert(i, key);
            return this;
        }

        /// <summary>移除全部关键帧（退化为常量 1）。</summary>
        /// <returns>本曲线（链式）。</returns>
        public ParticleCurve Clear()
        {
            _keys.Clear();
            return this;
        }

        /// <summary>按下标移除一个关键帧（越界忽略）。</summary>
        /// <param name="index">关键帧下标。</param>
        /// <returns>本曲线（链式）。</returns>
        public ParticleCurve RemoveKeyAt(int index)
        {
            if (index >= 0 && index < _keys.Count) _keys.RemoveAt(index);
            return this;
        }

        /// <summary>按归一化生命进度取值；超出两端时钳制到端点值；空曲线返回 1。</summary>
        /// <param name="t01">归一化生命进度（0~1）。</param>
        /// <returns>曲线值。</returns>
        public float Evaluate(float t01)
        {
            int n = _keys.Count;
            if (n == 0) return 1f;
            if (n == 1) return _keys[0].Value;
            if (t01 <= _keys[0].Time) return _keys[0].Value;
            if (t01 >= _keys[n - 1].Time) return _keys[n - 1].Value;

            int hi = 1;
            while (hi < n - 1 && _keys[hi].Time < t01) hi++;

            ParticleCurveKey a = _keys[hi - 1];
            ParticleCurveKey b = _keys[hi];
            float span = b.Time - a.Time;
            float k = span > 0f ? (t01 - a.Time) / span : 0f;
            if (Interpolation == ParticleCurveInterpolation.Smooth) k = k * k * (3f - 2f * k);
            return a.Value + (b.Value - a.Value) * k;
        }

        /// <summary>创建常量曲线（全程等于 <paramref name="value"/>）。</summary>
        /// <param name="value">常量值。</param>
        /// <returns>新曲线。</returns>
        public static ParticleCurve Constant(float value)
        {
            return new ParticleCurve().AddKey(0f, value);
        }

        /// <summary>创建线性渐变曲线（起点 <paramref name="from"/> → 终点 <paramref name="to"/>）。</summary>
        /// <param name="from">起点值（t=0）。</param>
        /// <param name="to">终点值（t=1）。</param>
        /// <returns>新曲线。</returns>
        public static ParticleCurve Linear(float from, float to)
        {
            return new ParticleCurve().AddKey(0f, from).AddKey(1f, to);
        }

        /// <summary>创建空曲线（等价于常量 1，即不调制原值）。</summary>
        /// <returns>新曲线。</returns>
        public static ParticleCurve Identity()
        {
            return new ParticleCurve();
        }
    }
}
