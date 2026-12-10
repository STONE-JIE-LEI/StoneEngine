using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 插值策略：定义类型 T 在 a→b 之间、按归一化进度 t∈[0,1] 的取值方式。
    /// 通过实现本接口可让 <see cref="Tween{T}"/> 支持任意自定义类型（如自定义结构体、配置文件字段等）。
    /// </summary>
    /// <typeparam name="T">被插值的值类型。</typeparam>
    public interface ILerp<T>
    {
        /// <summary>在 a 与 b 之间按 t 插值。t 通常∈[0,1]，但缓动过冲可能略超出该范围。</summary>
        T Lerp(T a, T b, float t);
    }

    /// <summary>
    /// 内置插值器集合：覆盖引擎常用数值与 MonoGame 基础类型。
    /// 通过 <see cref="Get{T}"/> 可按类型取用，未覆盖的类型需由调用方显式提供 <see cref="ILerp{T}"/>。
    /// </summary>
    public static class Lerpers
    {
        /// <summary>float 线性插值。</summary>
        public static readonly ILerp<float> Float = new FloatLerper();

        /// <summary>double 线性插值。</summary>
        public static readonly ILerp<double> Double = new DoubleLerper();

        /// <summary>int 线性插值（四舍五入取整）。</summary>
        public static readonly ILerp<int> Int = new IntLerper();

        /// <summary>Vector2 线性插值。</summary>
        public static readonly ILerp<Vector2> Vector2 = new Vector2Lerper();

        /// <summary>Vector3 线性插值。</summary>
        public static readonly ILerp<Vector3> Vector3 = new Vector3Lerper();

        /// <summary>Vector4 线性插值。</summary>
        public static readonly ILerp<Vector4> Vector4 = new Vector4Lerper();

        /// <summary>Color 线性插值（各通道独立插值）。</summary>
        public static readonly ILerp<Color> Color = new ColorLerper();

        /// <summary>Quaternion 球面插值（Slerp），旋转用此更自然，避免万向锁与路径偏移。</summary>
        public static readonly ILerp<Quaternion> Quaternion = new QuaternionSlerpLerper();

        /// <summary>
        /// 按类型取内置插值器。覆盖 float/double/int/Vector2/Vector3/Vector4/Color/Quaternion。
        /// 未覆盖的类型返回 null，需调用方提供自定义 <see cref="ILerp{T}"/>。
        /// </summary>
        public static ILerp<T>? Get<T>()
        {
            if (typeof(T) == typeof(float)) return (ILerp<T>)(object)Float;
            if (typeof(T) == typeof(double)) return (ILerp<T>)(object)Double;
            if (typeof(T) == typeof(int)) return (ILerp<T>)(object)Int;
            if (typeof(T) == typeof(Vector2)) return (ILerp<T>)(object)Vector2;
            if (typeof(T) == typeof(Vector3)) return (ILerp<T>)(object)Vector3;
            if (typeof(T) == typeof(Vector4)) return (ILerp<T>)(object)Vector4;
            if (typeof(T) == typeof(Color)) return (ILerp<T>)(object)Color;
            if (typeof(T) == typeof(Quaternion)) return (ILerp<T>)(object)Quaternion;
            return null;
        }

        private sealed class FloatLerper : ILerp<float>
        {
            public float Lerp(float a, float b, float t) => a + (b - a) * t;
        }

        private sealed class DoubleLerper : ILerp<double>
        {
            public double Lerp(double a, double b, float t) => a + (b - a) * t;
        }

        private sealed class IntLerper : ILerp<int>
        {
            public int Lerp(int a, int b, float t) => (int)Math.Round(a + (b - a) * (double)t);
        }

        private sealed class Vector2Lerper : ILerp<Vector2>
        {
            public Vector2 Lerp(Vector2 a, Vector2 b, float t) => Microsoft.Xna.Framework.Vector2.Lerp(a, b, t);
        }

        private sealed class Vector3Lerper : ILerp<Vector3>
        {
            public Vector3 Lerp(Vector3 a, Vector3 b, float t) => Microsoft.Xna.Framework.Vector3.Lerp(a, b, t);
        }

        private sealed class Vector4Lerper : ILerp<Vector4>
        {
            public Vector4 Lerp(Vector4 a, Vector4 b, float t) => Microsoft.Xna.Framework.Vector4.Lerp(a, b, t);
        }

        private sealed class ColorLerper : ILerp<Color>
        {
            public Color Lerp(Color a, Color b, float t) => Microsoft.Xna.Framework.Color.Lerp(a, b, t);
        }

        private sealed class QuaternionSlerpLerper : ILerp<Quaternion>
        {
            public Quaternion Lerp(Quaternion a, Quaternion b, float t) => Microsoft.Xna.Framework.Quaternion.Slerp(a, b, t);
        }
    }
}
