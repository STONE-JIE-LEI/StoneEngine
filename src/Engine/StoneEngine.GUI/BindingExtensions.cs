using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 数据绑定流式 API：从控件侧调用 <c>control.Bind(...)</c> 创建绑定。
    /// </summary>
    public static class BindingExtensions
    {
        /// <summary>
        /// 将控件属性绑定到数据源属性。
        /// </summary>
        /// <param name="target">可绑定控件。</param>
        /// <param name="targetProperty">控件侧属性名（如 "Text"、"Value"）。</param>
        /// <param name="source">数据源（实现 INotifyPropertyChanged 后可自动推送）。</param>
        /// <param name="sourceProperty">数据源属性名。</param>
        /// <param name="mode">绑定方向，默认 OneWay。</param>
        /// <param name="converter">可选值转换器。</param>
        /// <returns>已激活的 Binding 实例，调用 Unbind/Dispose 可断开。</returns>
        public static Binding Bind(this IBindableControl target, string targetProperty,
            object source, string sourceProperty,
            BindingMode mode = BindingMode.OneWay,
            IValueConverter converter = null)
        {
            return new Binding(target, targetProperty, source, sourceProperty, mode, converter);
        }
    }
}
