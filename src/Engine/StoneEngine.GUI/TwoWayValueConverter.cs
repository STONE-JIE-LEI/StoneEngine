using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Microsoft.Xna.Framework;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 双向数据源绑定的强类型转换器（独立模块专用，不依赖旧模块的字符串中转 <c>ParseInt</c> 协议）。
    /// <para>规则摘要：</para>
    /// <list type="bullet">
    /// <item>数值间互转：浮点→整数四舍五入（AwayFromZero），NaN/Infinity/超目标整数范围一律<strong>返回 false 拒写</strong>（绝不静默变 0）。</item>
    /// <item>字符串→数值/布尔/枚举：严格 TryParse（不变文化），半成品如 ""、"1."、"abc" 直接失败。</item>
    /// <item>枚举：名称字符串 / 底层整数值互转（普通枚举要求已定义值，[Flags] 允许位组合）。</item>
    /// <item>引擎值类型（Vector2/Color 等）：同类型直接引用传递，Point↔Vector2 显式互转；不再强转字符串。</item>
    /// <item>线性映射：控件值 = 源值 × Scale + Offset；反向 (控件值 - Offset) / Scale（Scale=0 时反向拒写）。</item>
    /// </list>
    /// </summary>
    public static class TwoWayValueConverter
    {
        private const NumberStyles IntStyles = NumberStyles.Integer;
        private const NumberStyles FloatStyles = NumberStyles.Float;

        /// <summary>判断类型是否为标量数值（不含 bool/char/enum）。</summary>
        public static bool IsNumericType(Type? type)
        {
            if (type == null) return false;
            Type t = Nullable.GetUnderlyingType(type) ?? type;
            if (!t.IsValueType) return false;
            return t == typeof(sbyte) || t == typeof(byte) || t == typeof(short) || t == typeof(ushort)
                || t == typeof(int) || t == typeof(uint) || t == typeof(long) || t == typeof(ulong)
                || t == typeof(float) || t == typeof(double) || t == typeof(decimal);
        }

        /// <summary>
        /// 源 → 控件 转换。源值为 null 时返回 false 且 <paramref name="error"/> 为 null（暂无值，静默跳过）。
        /// 文本目标支持可选复合格式串（来自 <paramref name="binding"/>.Format）。
        /// </summary>
        public static bool TryConvertFromSource(object? value, Type targetType, TwoWayDataBinding? binding,
            out object? result, out string? error)
        {
            result = null;
            error = null;
            if (targetType == null)
            {
                error = "目标类型为空";
                return false;
            }
            Type coreTarget = Nullable.GetUnderlyingType(targetType) ?? targetType;

            if (value == null)
            {
                if (!coreTarget.IsValueType || Nullable.GetUnderlyingType(targetType) != null) return true;
                error = null; // 非空值类型目标遇 null 源：按暂无值跳过
                return false;
            }

            if (IsNumericType(value.GetType()) && binding != null
                && (binding.Scale.HasValue || binding.Offset.HasValue))
            {
                double scale = binding.Scale ?? 1.0;
                double offset = binding.Offset ?? 0.0;
                try
                {
                    double raw = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    if (double.IsNaN(raw) || double.IsInfinity(raw))
                    {
                        error = "源数值为 NaN/Infinity，无法映射";
                        return false;
                    }
                    value = raw * scale + offset;
                }
                catch (Exception ex)
                {
                    error = "源数值映射失败：" + ex.Message;
                    return false;
                }
            }

            if (coreTarget == typeof(string) && binding?.Format != null && binding.Format.Length > 0)
            {
                try
                {
                    object arg = value is IFormattable ? value : value.ToString() ?? string.Empty;
                    result = string.Format(CultureInfo.InvariantCulture, binding.Format, arg);
                    return true;
                }
                catch (FormatException ex)
                {
                    error = $"格式串非法：{ex.Message}";
                    return false;
                }
            }

            return TryConvertScalar(value, coreTarget, out result, out error, fromSource: true);
        }

        /// <summary>
        /// 控件 → 源 回写转换（严格模式：半成品字符串、非法枚举、溢出、NaN 全部拒绝）。
        /// </summary>
        public static bool TryConvertToSource(object? controlValue, Type sourceType, TwoWayDataBinding? binding,
            out object? result, out string? error)
        {
            result = null;
            error = null;
            if (sourceType == null)
            {
                error = "源类型为空";
                return false;
            }
            Type underlyingNullable = Nullable.GetUnderlyingType(sourceType)!;
            Type coreSource = underlyingNullable != null ? underlyingNullable : sourceType;

            if (controlValue == null)
            {
                if (!coreSource.IsValueType || underlyingNullable != null) return true;
                error = "源字段不可为空";
                return false;
            }

            bool useMapping = IsNumericType(coreSource) && binding != null
                && (binding.Scale.HasValue || binding.Offset.HasValue);
            if (useMapping)
            {
                double scale = binding.Scale ?? 1.0;
                if (scale == 0.0)
                {
                    error = "Scale 不能为 0，无法从控件值反向推算源值";
                    return false;
                }
                if (!TryConvertToDouble(controlValue, out double rawNum, out error)) return false;
                double mapped = (rawNum - (binding!.Offset ?? 0.0)) / scale;
                return TryConvertNumeric(mapped, coreSource, out result, out error);
            }

            return TryConvertScalar(controlValue, coreSource, out result, out error, fromSource: false);
        }

        private static bool TryConvertScalar(object value, Type coreTarget, out object? result,
            out string? error, bool fromSource)
        {
            result = null;
            error = null;
            if (coreTarget.IsInstanceOfType(value))
            {
                result = value;
                return true;
            }

            if (coreTarget == typeof(string))
            {
                result = value is IFormattable formattable
                    ? formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty
                    : value.ToString() ?? string.Empty;
                return true;
            }

            if (coreTarget.IsEnum)
                return TryConvertEnum(value, coreTarget, out result, out error);

            if (IsNumericType(coreTarget))
            {
                if (value is string s)
                {
                    string trimmed = s.Trim();
                    if (trimmed.Length == 0)
                    {
                        error = "空文本不能转换为数值";
                        return false;
                    }
                    if (IsFloatingType(coreTarget))
                    {
                        if (double.TryParse(trimmed, FloatStyles, CultureInfo.InvariantCulture, out double d))
                            return TryConvertNumeric(d, coreTarget, out result, out error);
                        error = $"无法解析数值：{trimmed}";
                        return false;
                    }
                    if (long.TryParse(trimmed, IntStyles, CultureInfo.InvariantCulture, out long l))
                        return TryConvertNumeric(l, coreTarget, out result, out error);
                    if (decimal.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out decimal dec))
                        return TryConvertNumeric(dec, coreTarget, out result, out error);
                    error = $"无法解析整数：{trimmed}";
                    return false;
                }
                return TryConvertNumeric(value, coreTarget, out result, out error);
            }

            if (coreTarget == typeof(bool))
            {
                if (value is bool b) { result = b; return true; }
                if (value is string sb && bool.TryParse(sb.Trim(), out bool pb)) { result = pb; return true; }
                error = $"值不是布尔类型：{value}";
                return false;
            }

            // 引擎常用结构体显式互转
            if (coreTarget == typeof(Vector2) && value is Point p2)
            {
                result = new Vector2(p2.X, p2.Y);
                return true;
            }
            if (coreTarget == typeof(Point) && value is Vector2 v2p)
            {
                result = new Point((int)Math.Round(v2p.X, MidpointRounding.AwayFromZero),
                    (int)Math.Round(v2p.Y, MidpointRounding.AwayFromZero));
                return true;
            }

            error = $"不支持的类型转换：{value.GetType().Name} → {coreTarget.Name}";
            return false;
        }

        private static bool IsFloatingType(Type t)
            => t == typeof(float) || t == typeof(double) || t == typeof(decimal);

        private static bool TryConvertToDouble(object value, out double result, out string? error)
        {
            result = 0;
            error = null;
            if (value is string s)
            {
                if (!double.TryParse(s.Trim(), FloatStyles, CultureInfo.InvariantCulture, out result))
                {
                    error = $"无法解析数值：{s}";
                    return false;
                }
            }
            else if (IsNumericType(value.GetType()))
            {
                result = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }
            else
            {
                error = $"值不是数值：{value}";
                return false;
            }
            if (double.IsNaN(result) || double.IsInfinity(result))
            {
                error = "数值为 NaN/Infinity";
                return false;
            }
            return true;
        }

        private static bool TryConvertNumeric(object value, Type targetType, out object? result, out string? error)
        {
            result = null;
            error = null;
            if (!IsNumericType(value.GetType()))
            {
                error = $"值不是数值：{value}";
                return false;
            }

            // 整数目标：先取 double 校验有限性与近似边界，再做 AwayFromZero 四舍五入。
            if (!IsFloatingType(targetType))
            {
                double d;
                if (value is ulong ul)
                {
                    if (ul > (ulong)long.MaxValue) d = (double)ul; else d = (double)(long)ul;
                }
                else d = Convert.ToDouble(value, CultureInfo.InvariantCulture);

                if (double.IsNaN(d) || double.IsInfinity(d))
                {
                    error = "数值为 NaN/Infinity";
                    return false;
                }
                decimal rounded;
                try { rounded = decimal.Round(Convert.ToDecimal(value, CultureInfo.InvariantCulture), MidpointRounding.AwayFromZero); }
                catch
                {
                    // 超出 decimal 范围（极大 double/ulong）→ 下面范围检查拦截。
                    if (d > 1e28 || d < -1e28)
                    {
                        error = $"数值超出 {targetType.Name} 范围";
                        return false;
                    }
                    rounded = (decimal)d;
                }

                if (targetType == typeof(sbyte))
                {
                    if (rounded < sbyte.MinValue || rounded > sbyte.MaxValue) { error = RangeMsg(targetType); return false; }
                    result = (sbyte)rounded;
                }
                else if (targetType == typeof(byte))
                {
                    if (rounded < byte.MinValue || rounded > byte.MaxValue) { error = RangeMsg(targetType); return false; }
                    result = (byte)rounded;
                }
                else if (targetType == typeof(short))
                {
                    if (rounded < short.MinValue || rounded > short.MaxValue) { error = RangeMsg(targetType); return false; }
                    result = (short)rounded;
                }
                else if (targetType == typeof(ushort))
                {
                    if (rounded < ushort.MinValue || rounded > ushort.MaxValue) { error = RangeMsg(targetType); return false; }
                    result = (ushort)rounded;
                }
                else if (targetType == typeof(int))
                {
                    if (rounded < int.MinValue || rounded > int.MaxValue) { error = RangeMsg(targetType); return false; }
                    result = (int)rounded;
                }
                else if (targetType == typeof(uint))
                {
                    if (rounded < uint.MinValue || rounded > uint.MaxValue) { error = RangeMsg(targetType); return false; }
                    result = (uint)rounded;
                }
                else if (targetType == typeof(long))
                {
                    if (rounded < long.MinValue || rounded > long.MaxValue) { error = RangeMsg(targetType); return false; }
                    result = (long)rounded;
                }
                else if (targetType == typeof(ulong))
                {
                    if (rounded < ulong.MinValue || rounded > ulong.MaxValue) { error = RangeMsg(targetType); return false; }
                    result = (ulong)rounded;
                }
                else
                {
                    error = $"未支持的整数类型：{targetType.Name}";
                    return false;
                }
                return true;
            }

            if (targetType == typeof(float))
            {
                double df = value is float f0 ? f0 : Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(df) || double.IsInfinity(df) || Math.Abs(df) > float.MaxValue)
                {
                    error = $"数值超出 float 范围或为 NaN/Infinity：{df}";
                    return false;
                }
                result = (float)df;
                return true;
            }
            if (targetType == typeof(double))
            {
                double dd = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(dd) || double.IsInfinity(dd)) { error = "数值为 NaN/Infinity"; return false; }
                result = dd;
                return true;
            }
            if (targetType == typeof(decimal))
            {
                try
                {
                    decimal dm = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                    result = dm;
                    return true;
                }
                catch (Exception ex)
                {
                    error = $"数值超出 decimal 范围：{ex.Message}";
                    return false;
                }
            }
            error = $"未支持的数值类型：{targetType.Name}";
            return false;
        }

        private static string RangeMsg(Type t) => $"数值超出 {t.Name} 可表示范围";

        private static bool TryConvertEnum(object value, Type enumType, out object? result, out string? error)
        {
            result = null;
            error = null;
            bool isFlags = enumType.GetCustomAttribute<FlagsAttribute>() != null;
            if (value is Enum existing)
            {
                if (enumType.IsInstanceOfType(existing)) { result = existing; return true; }
                value = Convert.ChangeType(existing, Enum.GetUnderlyingType(enumType), CultureInfo.InvariantCulture);
            }
            if (value is string s)
            {
                string trimmed = s.Trim();
                if (trimmed.Length == 0) { error = "枚举文本为空"; return false; }
                if (Enum.TryParse(enumType, trimmed, ignoreCase: true, out object? parsed) && parsed != null
                    && (isFlags || Enum.IsDefined(enumType, parsed)))
                {
                    result = parsed;
                    return true;
                }
                // 尝试数值文本
                if (long.TryParse(trimmed, IntStyles, CultureInfo.InvariantCulture, out long lv))
                    value = lv;
                else
                {
                    error = $"无效枚举值：{trimmed}（{enumType.Name}）";
                    return false;
                }
            }
            if (IsNumericType(value.GetType()))
            {
                try
                {
                    Type ut = Enum.GetUnderlyingType(enumType);
                    if (!TryConvertNumeric(value, ut, out object? rawNum, out error) || rawNum == null)
                    {
                        error ??= $"枚举底层数值超出范围（{ut.Name}）";
                        return false;
                    }
                    object enumVal = Enum.ToObject(enumType, rawNum);
                    if (isFlags || Enum.IsDefined(enumType, enumVal))
                    {
                        result = enumVal;
                        return true;
                    }
                    error = $"未定义的枚举数值：{value}（{enumType.Name}）";
                    return false;
                }
                catch (Exception ex)
                {
                    error = $"枚举转换失败：{ex.Message}";
                    return false;
                }
            }
            error = $"无法将 {value.GetType().Name} 转换为枚举 {enumType.Name}";
            return false;
        }

        // ------------------------------------------------------------------
        // 集合转换（为列表类目标与后续集合绑定预留，S1 先交付强类型转换能力并单测）
        // ------------------------------------------------------------------

        /// <summary>
        /// 把源集合（数组、List、任意 IEnumerable）拍平为对象项列表；<paramref name="itemMemberPath"/> 非空时提取每项的该属性/字段值。
        /// </summary>
        public static bool TryFlattenCollection(object? sourceCollection, string? itemMemberPath,
            out List<object?> items, out string? error)
        {
            items = new List<object?>();
            error = null;
            if (sourceCollection == null) return true; // null 源视为空列表
            if (sourceCollection is string)
            {
                error = "字符串不能作为集合绑定源（请绑标量文本目标）";
                return false;
            }
            if (sourceCollection is not IEnumerable enumerable)
            {
                error = $"源不是集合类型：{sourceCollection.GetType().Name}";
                return false;
            }
            try
            {
                foreach (object? element in enumerable)
                {
                    if (string.IsNullOrWhiteSpace(itemMemberPath))
                    {
                        items.Add(element);
                    }
                    else
                    {
                        object? current = element;
                        foreach (string seg in itemMemberPath.Split('.'))
                        {
                            if (current == null) break;
                            current = ReadPublicMember(current, seg.Trim());
                        }
                        items.Add(current);
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = $"提取集合元素成员失败：{ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// 把控件项值列表按源成员声明的集合类型（T[] 或 List&lt;T&gt; 等）重建为目标 CLR 集合，供写回字段使用。
        /// </summary>
        public static bool TryBuildSourceCollection(IReadOnlyList<object?> itemValues, Type sourceCollectionType,
            out object? result, out string? error)
        {
            result = null;
            error = null;
            if (sourceCollectionType == null)
            {
                error = "源集合类型为空";
                return false;
            }
            Type coreType = Nullable.GetUnderlyingType(sourceCollectionType) ?? sourceCollectionType;
            Type? elemType = null;
            bool isArray = coreType.IsArray;
            if (isArray)
            {
                if (coreType.GetArrayRank() != 1) { error = "仅支持一维数组"; return false; }
                elemType = coreType.GetElementType();
            }
            else if (coreType.IsGenericType)
            {
                Type def = coreType.GetGenericTypeDefinition();
                if (def == typeof(List<>) || def == typeof(IList<>) || def == typeof(IReadOnlyList<>)
                    || def == typeof(IEnumerable<>) || def == typeof(ICollection<>))
                    elemType = coreType.GetGenericArguments()[0];
            }
            if (elemType == null)
            {
                error = $"不支持的源集合声明类型：{sourceCollectionType.Name}（请用 T[] 或 List<T>）";
                return false;
            }

            int count = itemValues?.Count ?? 0;
            if (isArray)
            {
                Array array = Array.CreateInstance(elemType, count);
                for (int i = 0; i < count; i++)
                {
                    if (!TryConvertToSource(itemValues![i], elemType, null, out object? converted, out string? elemErr))
                    {
                        error = $"第 {i + 1} 项无法转换为 {elemType.Name}：{elemErr}";
                        return false;
                    }
                    array.SetValue(converted, i);
                }
                result = array;
                return true;
            }

            Type listType = typeof(List<>).MakeGenericType(elemType);
            IList list = (IList)Activator.CreateInstance(listType)!;
            for (int i = 0; i < count; i++)
            {
                if (!TryConvertToSource(itemValues![i], elemType, null, out object? converted, out string? elemErr))
                {
                    error = $"第 {i + 1} 项无法转换为 {elemType.Name}：{elemErr}";
                    return false;
                }
                list.Add(converted);
            }
            result = list;
            return true;
        }

        private static object? ReadPublicMember(object instance, string name)
        {
            Type type = instance.GetType();
            PropertyInfo? prop = type.GetProperty(name,
                BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.GetIndexParameters().Length == 0) return prop.GetValue(instance);
            FieldInfo? field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field != null) return field.GetValue(instance);
            throw new MissingMemberException($"成员不存在或不可读：{type.Name}.{name}");
        }
    }
}
