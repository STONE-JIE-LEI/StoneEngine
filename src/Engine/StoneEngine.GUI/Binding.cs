using System;
using System.ComponentModel;
using System.Reflection;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 数据绑定：连接数据源属性与控件属性，按 <see cref="BindingMode"/> 自动同步。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 数据源侧使用标准 <see cref="INotifyPropertyChanged"/>（可绑定已有 ViewModel/Entity），
    /// 控件侧使用 <see cref="IBindableControl"/>（控件主动声明可绑定属性并通知变更）。
    /// 属性的实际读写通过反射 <see cref="PropertyInfo.GetValue"/> / <see cref="PropertyInfo.SetValue"/> 完成。
    /// </para>
    /// <para>
    /// 类型不一致时通过 <see cref="IValueConverter"/> 双向转换。
    /// OneTime 模式仅初始化时同步一次；OneWay 监听源变更推送目标；
    /// TwoWay 双向监听；OneWayToSource 监听目标变更回写源。
    /// </para>
    /// <para>
    /// 调用 <see cref="Unbind"/> 断开绑定并释放事件订阅，避免内存泄漏。
    /// </para>
    /// </remarks>
    public sealed class Binding : IDisposable
    {
        private readonly IBindableControl _target;
        private readonly string _targetProperty;
        private readonly object _source;
        private readonly string _sourceProperty;
        private readonly BindingMode _mode;
        private readonly IValueConverter _converter;

        private readonly PropertyInfo _sourcePropInfo;
        private readonly PropertyInfo _targetPropInfo;
        private bool _isUpdating = false;   // 防止双向绑定的递归推送
        private bool _disposed = false;

        /// <summary>当前绑定的方向模式。</summary>
        public BindingMode Mode => _mode;

        /// <summary>当前绑定是否已激活（未 Unbind/Dispose）。</summary>
        public bool IsActive => !_disposed;

        /// <summary>
        /// 创建并激活一个绑定。通常通过 <see cref="BindingExtensions.Bind"/> 扩展方法调用。
        /// </summary>
        /// <param name="target">可绑定控件（绑定目标）。</param>
        /// <param name="targetProperty">控件侧属性名（如 "Text"、"Value"）。</param>
        /// <param name="source">数据源（实现 <see cref="INotifyPropertyChanged"/> 或 <see cref="IBindableControl"/> 后可自动推送）。</param>
        /// <param name="sourceProperty">数据源属性名。</param>
        /// <param name="mode">绑定方向，默认 OneWay。</param>
        /// <param name="converter">可选值转换器。</param>
        public Binding(IBindableControl target, string targetProperty,
            object source, string sourceProperty,
            BindingMode mode = BindingMode.OneWay,
            IValueConverter converter = null)
        {
            _target = target ?? throw new ArgumentNullException(nameof(target));
            _targetProperty = targetProperty ?? throw new ArgumentNullException(nameof(targetProperty));
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _sourceProperty = sourceProperty ?? throw new ArgumentNullException(nameof(sourceProperty));
            _mode = mode;
            _converter = converter;

            // 反射缓存属性信息
            _targetPropInfo = _target.GetType().GetProperty(_targetProperty)
                ?? throw new ArgumentException(
                    $"控件 {_target.GetType().Name} 不存在可绑定属性 [{_targetProperty}]");
            _sourcePropInfo = _source.GetType().GetProperty(_sourceProperty)
                ?? throw new ArgumentException(
                    $"数据源 {_source.GetType().Name} 不存在属性 [{_sourceProperty}]");

            Activate();
        }

        private void Activate()
        {
            // 初始同步：所有模式都执行一次源 → 目标
            if (_mode != BindingMode.OneWayToSource)
            {
                PushSourceToTarget();
            }
            else
            {
                // OneWayToSource：初始化时目标 → 源
                PushTargetToSource();
            }

            // 持续监听：数据源可以是 ViewModel（INotifyPropertyChanged）
            // 也可以是控件（IBindableControl，如 ListBox.SelectedIndex → ProgressBar.Value）
            if (_mode == BindingMode.OneWay || _mode == BindingMode.TwoWay)
            {
                if (_source is INotifyPropertyChanged npc)
                {
                    npc.PropertyChanged += OnSourcePropertyChanged;
                }
                if (_source is IBindableControl bc)
                {
                    bc.BindablePropertyChanged += OnSourceBindablePropertyChanged;
                }
            }

            if (_mode == BindingMode.TwoWay || _mode == BindingMode.OneWayToSource)
            {
                _target.BindablePropertyChanged += OnTargetPropertyChanged;
            }
        }

        /// <summary>源属性变更 → 推送到目标属性。</summary>
        private void OnSourcePropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_disposed || _isUpdating) return;
            if (e.PropertyName != _sourceProperty && !string.IsNullOrEmpty(e.PropertyName)) return;
            PushSourceToTarget();
        }

        /// <summary>源为控件（IBindableControl）时：其属性变更 → 推送到目标属性。</summary>
        private void OnSourceBindablePropertyChanged(object sender, BindablePropertyChangedEventArgs e)
        {
            if (_disposed || _isUpdating) return;
            if (e.PropertyName != _sourceProperty) return;
            PushSourceToTarget();
        }

        /// <summary>目标属性变更 → 回写到源属性。</summary>
        private void OnTargetPropertyChanged(object sender, BindablePropertyChangedEventArgs e)
        {
            if (_disposed || _isUpdating) return;
            if (e.PropertyName != _targetProperty) return;
            PushTargetToSource();
        }

        /// <summary>读取源属性值，可选转换，写入目标属性。</summary>
        private void PushSourceToTarget()
        {
            try
            {
                _isUpdating = true;
                object value = _sourcePropInfo.GetValue(_source);
                if (_converter != null)
                {
                    value = _converter.Convert(value, _targetPropInfo.PropertyType);
                }
                value = ConvertType(value, _targetPropInfo.PropertyType);
                _targetPropInfo.SetValue(_target, value);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[Binding] 源→目标同步失败: {_sourceProperty} → {_targetProperty}: {ex.Message}");
            }
            finally
            {
                _isUpdating = false;
            }
        }

        /// <summary>读取目标属性值，可选转换，写入源属性。</summary>
        private void PushTargetToSource()
        {
            try
            {
                _isUpdating = true;
                object value = _targetPropInfo.GetValue(_target);
                if (_converter != null)
                {
                    value = _converter.ConvertBack(value, _sourcePropInfo.PropertyType);
                }
                value = ConvertType(value, _sourcePropInfo.PropertyType);
                _sourcePropInfo.SetValue(_source, value);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[Binding] 目标→源同步失败: {_targetProperty} → {_sourceProperty}: {ex.Message}");
            }
            finally
            {
                _isUpdating = false;
            }
        }

        /// <summary>基础类型转换：处理 int↔float、string↔int 等常见隐式/显式转换。</summary>
        private static object ConvertType(object value, Type targetType)
        {
            if (value == null) return GetDefaultValue(targetType);
            if (targetType.IsAssignableFrom(value.GetType())) return value;
            return System.Convert.ChangeType(value, targetType);
        }

        private static object GetDefaultValue(Type type)
        {
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }

        /// <summary>手动触发一次源→目标同步（OneWay/TwoWay 模式下有效）。</summary>
        public void UpdateTarget()
        {
            if (_disposed) return;
            if (_mode == BindingMode.OneWay || _mode == BindingMode.TwoWay || _mode == BindingMode.OneTime)
            {
                PushSourceToTarget();
            }
        }

        /// <summary>手动触发一次目标→源同步（TwoWay/OneWayToSource 模式下有效）。</summary>
        public void UpdateSource()
        {
            if (_disposed) return;
            if (_mode == BindingMode.TwoWay || _mode == BindingMode.OneWayToSource)
            {
                PushTargetToSource();
            }
        }

        /// <summary>断开绑定，退订事件。之后可安全丢弃 Binding 实例。</summary>
        public void Unbind()
        {
            if (_disposed) return;
            if (_source is INotifyPropertyChanged npc)
            {
                npc.PropertyChanged -= OnSourcePropertyChanged;
            }
            if (_source is IBindableControl bc)
            {
                bc.BindablePropertyChanged -= OnSourceBindablePropertyChanged;
            }
            _target.BindablePropertyChanged -= OnTargetPropertyChanged;
            _disposed = true;
        }

        public void Dispose() => Unbind();
    }
}
