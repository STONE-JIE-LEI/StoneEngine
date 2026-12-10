using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 效果数组参数契约：把一组数据（如光照数组）以指定名称写入 <see cref="Effect"/> 参数。
    /// 用于批量向 shader 传递数组参数（见 <see cref="EffectArrayParameter{T}"/> 与 <see cref="EffectArrayParameterCollection"/>）。
    /// </summary>
    public interface IEffectArrayParameter
    {
        /// <summary>把参数值应用到指定 effect 的命名参数。</summary>
        /// <param name="effect">目标 effect。</param>
        /// <param name="parameterName">参数名。</param>
        void Apply(Effect effect, string parameterName);
    }
}
