using System;
using System.Collections.Generic;

namespace StoneEngine.AI
{
    /// <summary>
    /// 通用黑板：以「键 → 值」保存 AI 决策（状态机条件、行为树节点、脚本）共享的运行时数据。
    /// <para>
    /// 值可以是 <see cref="bool"/> / <see cref="float"/> / <see cref="int"/> / <see cref="string"/>，
    /// 也可以是任意对象；键区分大小写（<see cref="StringComparer.Ordinal"/>），空键写入被忽略。
    /// </para>
    /// <para>
    /// 读取方法做宽容转换：数值类型与数值字符串互转；<see cref="GetBool"/> 把 bool / 非零数值 /
    /// 布尔或数值字符串 / 非空字符串归一为布尔（与状态机条件 <c>IsTrue</c>/<c>IsFalse</c> 同一规则，
    /// 见 <see cref="AICondition"/>）；转换失败或键缺失时返回调用方给出的 fallback。
    /// </para>
    /// <para>
    /// 事件 <see cref="Changed"/>：每次 <c>Set</c> 写入后触发（即使新旧值相同）；
    /// <see cref="Remove"/> 仅在键存在时以 <c>null</c> 触发；<see cref="Clear"/> 对每个被移除的键触发。
    /// 黑板不做线程同步——AI 更新在单线程游戏循环内进行。
    /// </para>
    /// </summary>
    public sealed class Blackboard
    {
        private readonly Dictionary<string, object?> _values = new Dictionary<string, object?>(StringComparer.Ordinal);

        /// <summary>当前全部键值（只读视图，底层随写入实时变化；不要在遍历时调用 Set/Remove/Clear）。</summary>
        public IReadOnlyDictionary<string, object?> Values => _values;

        /// <summary>
        /// 键值变化事件：参数为（键，新值）；删除键时新值为 <c>null</c>。
        /// 每次 <c>Set</c> 写入都会触发（即使值相同），<see cref="Clear"/> 对每个被移除的键各触发一次。
        /// </summary>
        public event Action<string, object?>? Changed;

        /// <summary>写入布尔值。</summary>
        /// <param name="key">键名；null/空字符串忽略。</param>
        /// <param name="value">值。</param>
        public void Set(string key, bool value) => SetCore(key, value);

        /// <summary>写入浮点值。</summary>
        /// <param name="key">键名；null/空字符串忽略。</param>
        /// <param name="value">值。</param>
        public void Set(string key, float value) => SetCore(key, value);

        /// <summary>写入整数值。</summary>
        /// <param name="key">键名；null/空字符串忽略。</param>
        /// <param name="value">值。</param>
        public void Set(string key, int value) => SetCore(key, value);

        /// <summary>写入字符串值（null 归一为空字符串）。</summary>
        /// <param name="key">键名；null/空字符串忽略。</param>
        /// <param name="value">值。</param>
        public void Set(string key, string? value) => SetCore(key, value ?? string.Empty);

        /// <summary>写入任意对象（可为 null，表示键存在但没有值）。</summary>
        /// <param name="key">键名；null/空字符串忽略。</param>
        /// <param name="value">值。</param>
        public void Set(string key, object? value) => SetCore(key, value);

        /// <summary>读取原始值；键不存在时返回 <c>null</c>（注意：键存在但值为 null 时也返回 null，可用 <see cref="Has"/> 区分）。</summary>
        /// <param name="key">键名。</param>
        public object? Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            return _values.TryGetValue(key, out object? value) ? value : null;
        }

        /// <summary>尝试读取原始值；键不存在（或键为空）时返回 false。</summary>
        /// <param name="key">键名。</param>
        /// <param name="value">取到的值（缺失时为 null）。</param>
        public bool TryGet(string key, out object? value)
        {
            if (string.IsNullOrEmpty(key)) { value = null; return false; }
            return _values.TryGetValue(key, out value);
        }

        /// <summary>黑板是否存在该键（值为 null 也算存在）。</summary>
        /// <param name="key">键名。</param>
        public bool Has(string key) => !string.IsNullOrEmpty(key) && _values.ContainsKey(key);

        /// <summary>以布尔方式读取：bool 原样；数值非零为真；字符串按「true/false、数值非零、其余非空为真」归一。</summary>
        /// <param name="key">键名。</param>
        /// <param name="fallback">键缺失或无法转换时的回退值。</param>
        public bool GetBool(string key, bool fallback = false)
        {
            if (string.IsNullOrEmpty(key) || !_values.TryGetValue(key, out object? value)) return fallback;
            return AIParameterValueParser.NormalizeBool(value);
        }

        /// <summary>以浮点方式读取：数值或数值字符串可转换；缺失/非数值返回 <paramref name="fallback"/>。</summary>
        /// <param name="key">键名。</param>
        /// <param name="fallback">键缺失或无法转换时的回退值。</param>
        public float GetFloat(string key, float fallback = 0f)
        {
            if (string.IsNullOrEmpty(key) || !_values.TryGetValue(key, out object? value)) return fallback;
            return AIParameterValueParser.TryGetNumber(value, out double number) ? (float)number : fallback;
        }

        /// <summary>以整数方式读取：数值或数值字符串向零截断；NaN/无穷或非数值返回 <paramref name="fallback"/>。</summary>
        /// <param name="key">键名。</param>
        /// <param name="fallback">键缺失或无法转换时的回退值。</param>
        public int GetInt(string key, int fallback = 0)
        {
            if (string.IsNullOrEmpty(key) || !_values.TryGetValue(key, out object? value)) return fallback;
            if (!AIParameterValueParser.TryGetNumber(value, out double number)) return fallback;
            if (double.IsNaN(number) || double.IsInfinity(number)) return fallback;
            if (number >= int.MaxValue) return int.MaxValue;
            if (number <= int.MinValue) return int.MinValue;
            return (int)number;
        }

        /// <summary>以字符串方式读取：字符串原样；bool 归一为 "true"/"false"；数值用不变文化格式化。</summary>
        /// <param name="key">键名。</param>
        /// <param name="fallback">键缺失或值为 null 时的回退值。</param>
        public string GetString(string key, string fallback = "")
        {
            if (string.IsNullOrEmpty(key) || !_values.TryGetValue(key, out object? value) || value == null) return fallback;
            return AIParameterValueParser.ToText(value);
        }

        /// <summary>移除键；键存在时触发 <see cref="Changed"/>（新值为 null）；键不存在时什么都不做。</summary>
        /// <param name="key">键名。</param>
        public void Remove(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (_values.Remove(key)) Changed?.Invoke(key, null);
        }

        /// <summary>清空全部键；对每个被移除的键触发 <see cref="Changed"/>（新值为 null）。</summary>
        public void Clear()
        {
            if (_values.Count == 0) return;
            if (Changed == null) { _values.Clear(); return; }
            // 先快照键再清空：允许事件处理器在回调里重新写入而不破坏遍历。
            var keys = new List<string>(_values.Keys);
            _values.Clear();
            for (int i = 0; i < keys.Count; i++) Changed.Invoke(keys[i], null);
        }

        // ==================== 内部实现 ====================

        private void SetCore(string key, object? value)
        {
            if (string.IsNullOrEmpty(key)) return;
            _values[key] = value;
            Changed?.Invoke(key, value);
        }
    }
}
