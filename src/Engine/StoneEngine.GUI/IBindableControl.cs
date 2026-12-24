using System;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 可绑定控件接口：UI 控件实现此接口后即可参与数据绑定。
    /// </summary>
    /// <remarks>
    /// 设计要点：
    /// <list type="bullet">
    /// <item>控件只需实现此接口声明"我支持绑定"并通知属性变更，
    ///       属性的读写与变更同步由外部绑定实现（事件监听方）处理。</item>
    /// <item>数据源侧使用标准 <c>System.ComponentModel.INotifyPropertyChanged</c>，
    ///       可直接绑定已有 ViewModel / Entity，无需适配。</item>
    /// <item>控件在可绑定属性的 setter 末尾调用
    ///       <c>RaiseBindablePropertyChanged(nameof(Property))</c> 即可。</item>
    /// </list>
    /// </remarks>
    public interface IBindableControl
    {
        /// <summary>
        /// 当可绑定属性值变更时触发。事件监听方订阅此事件
        /// 在需要时同步数据源。
        /// </summary>
        event EventHandler<BindablePropertyChangedEventArgs> BindablePropertyChanged;
    }
}
