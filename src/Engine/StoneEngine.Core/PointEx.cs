using Microsoft.Xna.Framework;
using Point = Microsoft.Xna.Framework.Point;

namespace StoneEngine.Core
{
    /// <summary>
    /// <see cref="Point"/>的拓展工具集
    /// </summary>
    public static class PointEx
    {
        /// <summary>
        /// 转换为<see cref="Size2"/>类型，返回一个新的<see cref="Size2"/>对象
        /// </summary>
        /// <param name="value"><see cref="Point"/>类型的值</param>
        /// <returns></returns>
        public static Size2 ToSize2(this Point value)
        {
            return new Size2(value.X, value.Y);
        }
    }
}
