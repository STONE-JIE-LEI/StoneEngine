using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 通用值转换器：通过用户提供的两个 Func 完成双向转换。
    /// 适合简单场景，避免为每种转换都写一个类。
    /// </summary>
    public sealed class DelegateConverter : IValueConverter
    {
        private readonly Func<object, Type, object> _convert;
        private readonly Func<object, Type, object> _convertBack;

        /// <param name="convert">源→目标 转换函数（value, targetType）=> result。</param>
        /// <param name="convertBack">目标→源 转换函数。OneWay 绑定时可传 null。</param>
        public DelegateConverter(
            Func<object, Type, object> convert,
            Func<object, Type, object> convertBack = null)
        {
            _convert = convert ?? throw new ArgumentNullException(nameof(convert));
            _convertBack = convertBack;
        }

        /// <inheritdoc/>
        public object Convert(object value, Type targetType) => _convert(value, targetType);

        /// <inheritdoc/>
        public object ConvertBack(object value, Type sourceType) =>
            _convertBack?.Invoke(value, sourceType) ?? value;
    }

    /// <summary>
    /// 通用格式化转换器：将任意值通过 ToString(format) 转换为字符串。
    /// 仅支持源→目标方向（OneWay/OneTime）。
    /// </summary>
    public sealed class StringFormatConverter : IValueConverter
    {
        private readonly string _format;

        /// <param name="format">.NET 标准格式字符串，如 "F2"、"P0"、"N1"。</param>
        public StringFormatConverter(string format = null)
        {
            _format = format;
        }

        /// <summary>按格式字符串转换：<see cref="IFormattable"/> 走 ToString(format)，其余直接 ToString()。</summary>
        public object Convert(object value, Type targetType)
        {
            if (value == null) return string.Empty;
            if (targetType != typeof(string)) return value;
            if (value is IFormattable formattable)
                return formattable.ToString(_format, null);
            return value.ToString();
        }

        /// <summary>字符串 → 源类型：尝试 <see cref="Convert.ChangeType(object, Type)"/>，失败则原样返回。</summary>
        public object ConvertBack(object value, Type sourceType)
        {
            // 字符串 → 源类型：尝试 System.Convert
            if (value is string s && sourceType != typeof(string))
            {
                try { return System.Convert.ChangeType(s, sourceType); }
                catch { return value; }
            }
            return value;
        }
    }
}
