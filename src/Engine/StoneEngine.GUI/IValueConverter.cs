using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 值转换器接口：在数据源与控件属性类型不一致时进行双向转换。
    /// </summary>
    /// <remarks>
    /// 典型场景：
    /// <list type="bullet">
    /// <item>int → string（数值显示为文本）</item>
    /// <item>float → Color（血量百分比 → 颜色，如 &lt;30% 显示红色）</item>
    /// <item>bool → Visibility（布尔 → 可见性枚举）</item>
    /// <item>enum → string（枚举值 → 显示文本）</item>
    /// </list>
    /// </remarks>
    public interface IValueConverter
    {
        /// <summary>源 → 目标 转换（OneWay / TwoWay / OneTime 时调用）。</summary>
        /// <param name="value">源属性的当前值。</param>
        /// <param name="targetType">目标属性的类型。</param>
        /// <returns>转换后的值，可直接赋给目标属性。</returns>
        object Convert(object value, Type targetType);

        /// <summary>目标 → 源 转换（TwoWay / OneWayToSource 时调用）。</summary>
        /// <param name="value">目标属性的当前值。</param>
        /// <param name="sourceType">源属性的类型。</param>
        /// <returns>转换后的值，可直接赋给源属性。</returns>
        object ConvertBack(object value, Type sourceType);
    }
}
