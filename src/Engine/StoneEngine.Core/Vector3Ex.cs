using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// <see cref="Vector3"/> 的扩展工具集。
    /// 注：本类目前仅含分量设定扩展方法，且扩展方法无法修改值类型入参（见各方法说明），属历史遗留。
    /// </summary>
    public static class Vector3Ex
    {
        /// <summary>
        /// 设定 X 分量的扩展方法。
        /// </summary>
        /// <param name="value">目标向量。</param>
        /// <param name="x">新的 X 分量。</param>
        public static void SetX(this ref Vector3 value, float x)
        {
            value.X = x;
        }

        /// <summary>
        /// 设定 Y 分量的扩展方法。
        /// </summary>
        /// <param name="value">目标向量。</param>
        /// <param name="y">新的 Y 分量。</param>
        public static void SetY(this ref Vector3 value, float y)
        {
            value.Y = y;
        }

        /// <summary>
        /// 设定 Z 分量的扩展方法。
        /// </summary>
        /// <param name="value">目标向量。</param>
        /// <param name="z">新的 Z 分量。</param>
        public static void SetZ(this ref Vector3 value, float z)
        {
            value.Z = z;
        }
    }
}
