using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 效果数组参数集合：按名称管理一组 <see cref="IEffectArrayParameter"/>，
    /// 支持 <see cref="Add{T}"/> 快捷创建数组参数，并可整体 <see cref="ApplyTo"/> 应用到 effect。
    /// 常用于向 shader 批量传递光照数组等。
    /// <para>
    /// ★ 2026-12-02（B4）分类：<b>数据通道容器</b>，不是引擎维护的运行时结构。
    /// 它每帧被 <c>Clear()</c> + 批量 <c>Add</c> 重建（见 <c>Light2DRenderer</c> 的
    /// <c>_lightParams</c>），变更事件只会产生大量无用通知 —— 因此<b>不套用集合事件规范</b>
    /// （与「资产/DTO 例外」同源）。
    /// </para>
    /// <para>
    /// <b>类型与构造保持 public</b>：它出现在公开签名
    /// <c>ILight2D.WriteToEffect(EffectArrayParameterCollection, int)</c> 的参数里，
    /// 自定义灯光必须能看到并写入它；它不是"外部不该碰"的内部结构。
    /// </para>
    /// </summary>
    public class EffectArrayParameterCollection : IDictionary<string, IEffectArrayParameter>
    {
        private readonly Dictionary<string, IEffectArrayParameter> _parameters = new();

        /// <summary>参数名集合。</summary>
        public ICollection<string> Keys => _parameters.Keys;

        /// <summary>参数值集合。</summary>
        public ICollection<IEffectArrayParameter> Values => _parameters.Values;

        /// <summary>参数数量。</summary>
        public int Count => _parameters.Count;

        /// <summary>是否只读（恒为 false）。</summary>
        public bool IsReadOnly => false;

        /// <summary>按名称存取参数。</summary>
        /// <param name="key">参数名。</param>
        /// <returns>参数。</returns>
        public IEffectArrayParameter this[string key] 
        { 
            get => _parameters[key];
            set => _parameters[key] = value; 
        }

        /// <summary>快捷创建并注册一个 <see cref="EffectArrayParameter{T}"/>（同名重复抛 <see cref="InvalidOperationException"/>）。</summary>
        /// <typeparam name="T">数组元素类型（struct）。</typeparam>
        /// <param name="name">参数名。</param>
        /// <param name="maxLength">数组长度。</param>
        public void Add<T>(string name, int maxLength) where T : struct
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("[EffectArrayParameterCollection] 参数名不能为空。", nameof(name));
            if (_parameters.ContainsKey(name))
            {
                throw new InvalidOperationException($"Parameter '{name}' already registered.");
            }
            _parameters[name] = new EffectArrayParameter<T>(maxLength);
        }

        /// <summary>注册已有参数（同名重复抛 <see cref="InvalidOperationException"/>）。</summary>
        /// <param name="key">参数名。</param>
        /// <param name="value">参数。</param>
        public void Add(string key, IEffectArrayParameter value)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("[EffectArrayParameterCollection] 参数名不能为空。", nameof(key));
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            if (_parameters.ContainsKey(key))
            {
                throw new InvalidOperationException($"Parameter '{key}' already registered.");
            }
            _parameters[key] = value;
        }

        /// <inheritdoc cref="Add(string, IEffectArrayParameter)"/>
        public void Add(KeyValuePair<string, IEffectArrayParameter> item)
        {
            Add(item.Key, item.Value);
        }

        /// <summary>按名称取参数（强类型）。</summary>
        /// <typeparam name="TKey">参数接口类型。</typeparam>
        /// <param name="name">参数名。</param>
        /// <returns>参数。</returns>
        public TKey Get<TKey>(string name) where TKey : IEffectArrayParameter
        {
            return (TKey)Get(name);
        }

        /// <summary>按名称取参数；未注册抛 <see cref="KeyNotFoundException"/>。</summary>
        /// <param name="name">参数名。</param>
        /// <returns>参数。</returns>
        public IEffectArrayParameter Get(string name)
        {
            if (_parameters.TryGetValue(name, out var param))
            {
                return param ?? throw new InvalidOperationException($"Parameter '{name}' is not of {nameof(param)}");
            }
            throw new KeyNotFoundException($"Parameter '{name}' not registered.");
        }

        /// <summary>移除参数。</summary>
        /// <param name="key">参数名。</param>
        /// <returns>移除成功返回 true。</returns>
        public bool Remove(string key)
        {
            return ((IDictionary<string, IEffectArrayParameter>)_parameters).Remove(key);
        }

        /// <inheritdoc/>
        public bool TryGetValue(string key, [MaybeNullWhen(false)] out IEffectArrayParameter value)
        {
            return _parameters.TryGetValue(key, out value);
        }     

        /// <inheritdoc/>
        public void CopyTo(KeyValuePair<string, IEffectArrayParameter>[] array, int arrayIndex)
        {
            ((ICollection<KeyValuePair<string, IEffectArrayParameter>>)_parameters).CopyTo(array, arrayIndex);
        }

        /// <inheritdoc/>
        public bool Remove(KeyValuePair<string, IEffectArrayParameter> item)
        {
            return ((ICollection<KeyValuePair<string, IEffectArrayParameter>>)_parameters).Remove(item);
        }

        /// <summary>是否包含指定参数名与实例。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="parameter">参数实例。</param>
        /// <returns>包含返回 true。</returns>
        public bool Contains(string name, IEffectArrayParameter parameter)
        {
            return _parameters.ContainsKey(name) && _parameters.ContainsValue(parameter);
        }

        /// <inheritdoc/>
        public bool Contains(KeyValuePair<string, IEffectArrayParameter> keyValuePairs)
        {
            return _parameters.ContainsKey(keyValuePairs.Key) && _parameters.ContainsValue(keyValuePairs.Value);
        }

        /// <summary>是否包含指定参数名。</summary>
        /// <param name="name">参数名。</param>
        /// <returns>包含返回 true。</returns>
        public bool ContainsKey(string name)
        {
            return _parameters.ContainsKey(name);
        }

        /// <summary>是否包含指定参数实例。</summary>
        /// <param name="parameter">参数实例。</param>
        /// <returns>包含返回 true。</returns>
        public bool ContainsValue(IEffectArrayParameter parameter)
        {
            return _parameters.ContainsValue(parameter);
        }

        /// <summary>清空全部参数。</summary>
        public void Clear()
        {
            _parameters.Clear();
        }

        /// <summary>把集合内所有参数应用到指定 effect。</summary>
        /// <param name="effect">目标 effect。</param>
        public void ApplyTo(Effect effect)
        {
            foreach (var kvp in _parameters)
            {
                kvp.Value.Apply(effect, kvp.Key);
            }
        }

        /// <inheritdoc/>
        public IEnumerator<KeyValuePair<string, IEffectArrayParameter>> GetEnumerator()
        {
            return _parameters.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        } 
    }
}
