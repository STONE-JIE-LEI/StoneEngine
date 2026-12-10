using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// <see cref="IBindableControl.BindablePropertyChanged"/> 事件参数。
    /// 携带发生变更的属性名称，供 <see cref="Binding"/> 判断是否需要同步。
    /// </summary>
    public class BindablePropertyChangedEventArgs : EventArgs
    {
        /// <summary>发生变更的可绑定属性名称。</summary>
        public string PropertyName { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="propertyName">发生变更的可绑定属性名称（null 视为空字符串）。</param>
        public BindablePropertyChangedEventArgs(string propertyName)
        {
            PropertyName = propertyName ?? string.Empty;
        }
    }
}
