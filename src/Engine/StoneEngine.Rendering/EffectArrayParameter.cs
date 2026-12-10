using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 泛型效果数组参数：把 <typeparamref name="T"/>[] 数据按名称写入 <see cref="Effect"/> 参数。
    /// 支持 Vector2/Vector3/Vector4/float/Matrix（Color 请用 Vector3=RGB 或 Vector4=RGBA）。
    /// 用于向 shader 批量传递数组（如光照数组）。
    /// </summary>
    /// <typeparam name="T">数组元素类型（struct）。</typeparam>
    public class EffectArrayParameter<T> : IEffectArrayParameter where T : struct
    {
        private T[] _array;

        private static readonly Action<EffectParameter, T[]> _setValueAction = CreateSetValueAction();

        private static Action<EffectParameter, T[]> CreateSetValueAction()
        {
            // 使用类型字典缓存委托（也可用 if 链，性能基本相同）
            var type = typeof(T);
            if (type == typeof(Vector2))
                return (param, arr) => param.SetValue((Vector2[])(object)arr);
            if (type == typeof(Vector3))
                return (param, arr) => param.SetValue((Vector3[])(object)arr);
            if (type == typeof(Vector4))
                return (param, arr) => param.SetValue((Vector4[])(object)arr);
            if (type == typeof(float))
                return (param, arr) => param.SetValue((float[])(object)arr);
            if (type == typeof(Matrix))
                return (param, arr) => param.SetValue((Matrix[])(object)arr);
            // 如果需要其他类型，可继续添加，但 Color 不支持，请使用 Vector3/Vector4
            throw new NotSupportedException(
                $"Type '{type.Name}' is not supported for EffectParameter.SetValue. " +
                "Use Vector2, Vector3, Vector4, float, or Matrix instead. For colors, use Vector3 (RGB) or Vector4 (RGBA).");
        }

        /// <summary>构造指定最大长度的数组参数。</summary>
        /// <param name="maximumLength">数组长度。</param>
        public EffectArrayParameter(int maximumLength)
        {
            _array = new T[maximumLength];
        }

        /// <summary>按下标读写数组元素。</summary>
        /// <param name="index">下标。</param>
        /// <returns>元素。</returns>
        public T this[int index]
        {
            get { return _array[index]; }
            set { _array[index] = value; }
        }

        /// <summary>获取底层数组。</summary>
        /// <returns>数组。</returns>
        public T[] GetArray()
        {
            return _array;
        }

        /// <summary>替换底层数组。</summary>
        /// <param name="array">新数组。</param>
        public void SetArray(T[] array)
        {
            _array = array;
        }

        /// <summary>把数组应用到指定 effect 的命名参数（参数不存在时静默跳过）。</summary>
        /// <param name="effect">目标 effect。</param>
        /// <param name="parameterName">参数名。</param>
        public void Apply(Effect effect, string parameterName)
        {
            var param = effect?.Parameters[parameterName];
            if (param != null)
            {
                _setValueAction(param, _array);
            }
        }
    }
}
