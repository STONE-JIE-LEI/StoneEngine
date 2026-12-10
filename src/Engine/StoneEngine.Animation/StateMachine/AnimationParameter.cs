using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>动画参数类型。</summary>
    /// <remarks>
    /// ★ 新增值一律<b>追加在末尾</b>（不改既有序号）⇒ 旧 `.asm` 与旧二进制读到的类型不变。
    /// <see cref="String"/> / <see cref="Vector2"/> / <see cref="Vector3"/> / <see cref="Vector4"/>
    /// 是 .asm v4 起的类型（条件与黑板本来就支持这些<b>值</b>，此前只是<b>声明</b>里没有）。
    /// </remarks>
    public enum AnimationParameterType
    {
        /// <summary>浮点数，用于速度、方向量等连续值。</summary>
        Float = 0,
        /// <summary>整数，用于枚举式状态编号。</summary>
        Int = 1,
        /// <summary>布尔，用于开关式条件。</summary>
        Bool = 2,
        /// <summary>触发器：一次性参数，被条件判定命中后自动清除。</summary>
        Trigger = 3,
        /// <summary>字符串（按序号比较）。</summary>
        String = 4,
        /// <summary>二维向量。</summary>
        Vector2 = 5,
        /// <summary>三维向量。</summary>
        Vector3 = 6,
        /// <summary>四维向量。</summary>
        Vector4 = 7,
    }

    /// <summary>参数类型的小工具（分量数 / 默认值是否可有）。</summary>
    public static class AnimationParameterTypes
    {
        /// <summary>该类型的向量分量数（非向量类型返回 0）。</summary>
        /// <param name="type">参数类型。</param>
        public static int ComponentCount(AnimationParameterType type) => type switch
        {
            AnimationParameterType.Vector2 => 2,
            AnimationParameterType.Vector3 => 3,
            AnimationParameterType.Vector4 => 4,
            _ => 0,
        };

        /// <summary>该类型是否为向量。</summary>
        /// <param name="type">参数类型。</param>
        public static bool IsVector(AnimationParameterType type) => ComponentCount(type) > 0;

        /// <summary>该类型是否带默认值（触发器是"一次性事件"，没有默认值）。</summary>
        /// <param name="type">参数类型。</param>
        public static bool HasDefault(AnimationParameterType type) => type != AnimationParameterType.Trigger;
    }

    /// <summary>
    /// 动画参数定义（资产侧）：只描述名称、类型与默认值，不保存运行时数值。
    /// 运行时数值统一保存在 <see cref="AnimationBlackboard"/> 中，
    /// 因此同一份状态机资产可以被多个实例共享而互不干扰。
    /// </summary>
    public sealed class AnimationParameter
    {
        /// <summary>参数名称（状态机内唯一，条件按名称引用）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>参数类型。</summary>
        public AnimationParameterType Type { get; set; } = AnimationParameterType.Float;

        /// <summary>Float 类型默认值。</summary>
        public float DefaultFloat { get; set; }

        /// <summary>Int 类型默认值。</summary>
        public int DefaultInt { get; set; }

        /// <summary>Bool 类型默认值。</summary>
        public bool DefaultBool { get; set; }

        /// <summary>String 类型默认值。</summary>
        public string DefaultString { get; set; } = string.Empty;

        /// <summary>
        /// 向量类型默认值（固定 4 个分量，按 <see cref="AnimationParameterTypes.ComponentCount"/> 取前 N 个；
        /// 非向量类型忽略）。
        /// </summary>
        public float[] DefaultVector { get; set; } = new float[4];

        /// <summary>创建空参数定义。</summary>
        public AnimationParameter() { }

        /// <summary>创建指定名称与类型的参数定义。</summary>
        /// <param name="name">参数名称。</param>
        /// <param name="type">参数类型。</param>
        public AnimationParameter(string name, AnimationParameterType type)
        {
            Name = name;
            Type = type;
        }

        /// <summary>读取向量默认值的某个分量（越界或非向量返回 0）。</summary>
        /// <param name="index">分量下标（0=X / 1=Y / 2=Z / 3=W）。</param>
        public float GetDefaultComponent(int index)
            => index >= 0 && index < DefaultVector.Length ? DefaultVector[index] : 0f;

        /// <summary>写入向量默认值的某个分量（越界忽略）。</summary>
        /// <param name="index">分量下标（0=X / 1=Y / 2=Z / 3=W）。</param>
        /// <param name="value">分量值。</param>
        public void SetDefaultComponent(int index, float value)
        {
            if (index < 0 || index >= DefaultVector.Length) return;
            DefaultVector[index] = value;
        }
    }

    /// <summary>
    /// 参数黑板（运行时侧）：按名称保存状态机参数的当前值。
    /// Trigger 为一次性参数——由 <c>SetTrigger</c> 置位，被过渡条件判定命中时自动清除。
    /// </summary>
    public sealed class AnimationBlackboard
    {
        private readonly Dictionary<string, float> _floats = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _ints = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> _bools = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly HashSet<string> _triggers = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _strings = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, float[]> _vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);

        /// <summary>设置浮点参数。</summary>
        public void SetFloat(string name, float value) => _floats[name] = value;

        /// <summary>读取浮点参数；不存在时返回 <paramref name="fallback"/>。</summary>
        public float GetFloat(string name, float fallback = 0f)
            => _floats.TryGetValue(name, out float v) ? v : fallback;

        /// <summary>设置整数参数。</summary>
        public void SetInt(string name, int value) => _ints[name] = value;

        /// <summary>读取整数参数；不存在时返回 <paramref name="fallback"/>。</summary>
        public int GetInt(string name, int fallback = 0)
            => _ints.TryGetValue(name, out int v) ? v : fallback;

        /// <summary>设置布尔参数。</summary>
        public void SetBool(string name, bool value) => _bools[name] = value;

        /// <summary>读取布尔参数；不存在时返回 <paramref name="fallback"/>。</summary>
        public bool GetBool(string name, bool fallback = false)
            => _bools.TryGetValue(name, out bool v) ? v : fallback;

        /// <summary>置位触发器（下次被条件判定时消费）。</summary>
        public void SetTrigger(string name) => _triggers.Add(name);

        /// <summary>设置字符串参数（供 String 类型的过渡条件比较）。</summary>
        public void SetString(string name, string? value) => _strings[name] = value ?? string.Empty;

        /// <summary>读取字符串参数；不存在时返回 <paramref name="fallback"/>。</summary>
        public string GetString(string name, string fallback = "")
            => _strings.TryGetValue(name, out string? v) ? v : fallback;

        /// <summary>是否存在该字符串参数（区分"未设置"与"设置为空串"）。</summary>
        public bool HasString(string name) => _strings.ContainsKey(name);

        /// <summary>
        /// 写入向量参数（Vector2/3/4 共用）。
        /// 引擎层不依赖 MonoGame 类型 ⇒ 用分量数组表达；分量数由调用方保证为 2~4。
        /// </summary>
        /// <param name="name">参数名。</param>
        /// <param name="components">分量（2~4 个）。</param>
        public void SetVector(string name, params float[] components)
            => _vectors[name] = components ?? Array.Empty<float>();

        /// <summary>写入二维向量参数。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="x">X 分量。</param>
        /// <param name="y">Y 分量。</param>
        public void SetVector2(string name, float x, float y) => _vectors[name] = new[] { x, y };

        /// <summary>写入三维向量参数。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="x">X 分量。</param>
        /// <param name="y">Y 分量。</param>
        /// <param name="z">Z 分量。</param>
        public void SetVector3(string name, float x, float y, float z) => _vectors[name] = new[] { x, y, z };

        /// <summary>写入四维向量参数。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="x">X 分量。</param>
        /// <param name="y">Y 分量。</param>
        /// <param name="z">Z 分量。</param>
        /// <param name="w">W 分量。</param>
        public void SetVector4(string name, float x, float y, float z, float w) => _vectors[name] = new[] { x, y, z, w };

        /// <summary>读取向量的第 <paramref name="index"/> 个分量；参数不存在或分量不足返回 0（与 <see cref="GetNumber"/> 的"缺失即 0"一致）。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="index">分量下标（从 0 起）。</param>
        /// <param name="value">分量值。</param>
        /// <returns>取到返回 true；参数缺失或分量越界返回 false（<paramref name="value"/> 为 0）。</returns>
        public bool TryGetVectorComponent(string name, int index, out float value)
        {
            value = 0f;
            if (index < 0) return false;
            if (!_vectors.TryGetValue(name, out float[]? comps) || index >= comps.Length) return false;
            value = comps[index];
            return true;
        }

        /// <summary>向量参数的分量数；参数不存在返回 0。</summary>
        /// <param name="name">参数名。</param>
        public int GetVectorLength(string name)
            => _vectors.TryGetValue(name, out float[]? comps) ? comps.Length : 0;

        /// <summary>
        /// 以数值方式读取参数：优先取 Float 值，其次取 Int 值，都不存在时返回 0。
        /// 供过渡条件做大小比较，避免调用方关心参数到底是 Float 还是 Int。
        /// </summary>
        public float GetNumber(string name)
        {
            if (_floats.TryGetValue(name, out float f)) return f;
            if (_ints.TryGetValue(name, out int i)) return i;
            return 0f;
        }

        /// <summary>触发器是否已置位（不消费）。</summary>
        public bool IsTriggerSet(string name) => _triggers.Contains(name);

        /// <summary>手动消费（清除）触发器。</summary>
        public void ConsumeTrigger(string name) => _triggers.Remove(name);

        /// <summary>按参数定义写入各类型的默认值。</summary>
        /// <param name="parameters">参数定义集合；null 时不做任何事。</param>
        public void ApplyDefaults(IEnumerable<AnimationParameter>? parameters)
        {
            if (parameters == null) return;
            foreach (AnimationParameter p in parameters)
            {
                switch (p.Type)
                {
                    case AnimationParameterType.Float:
                        _floats[p.Name] = p.DefaultFloat;
                        break;
                    case AnimationParameterType.Int:
                        _ints[p.Name] = p.DefaultInt;
                        break;
                    case AnimationParameterType.Bool:
                        _bools[p.Name] = p.DefaultBool;
                        break;
                    case AnimationParameterType.Trigger:
                        _triggers.Remove(p.Name);
                        break;
                    case AnimationParameterType.String:
                        _strings[p.Name] = p.DefaultString ?? string.Empty;
                        break;
                    case AnimationParameterType.Vector2:
                    case AnimationParameterType.Vector3:
                    case AnimationParameterType.Vector4:
                    {
                        int n = AnimationParameterTypes.ComponentCount(p.Type);
                        var v = new float[4];
                        for (int i = 0; i < n; i++) v[i] = p.GetDefaultComponent(i);
                        _vectors[p.Name] = v;
                        break;
                    }
                }
            }
        }

        /// <summary>清空全部运行时数值（触发器一并清除）。</summary>
        public void Reset()
        {
            _floats.Clear();
            _ints.Clear();
            _bools.Clear();
            _triggers.Clear();
            _strings.Clear();
            _vectors.Clear();
        }
    }
}
