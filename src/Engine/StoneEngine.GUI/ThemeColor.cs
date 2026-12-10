using System.Xml.Serialization;
using Microsoft.Xna.Framework;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 可 XML 序列化的颜色包装类。
    /// 序列化为紧凑的属性形式：&lt;SurfaceInput r="26" g="28" b="36" a="255" /&gt;
    /// 支持 <see cref="Color"/> 的隐式转换，可直接赋值给 MonoGame Color 字段/属性。
    /// </summary>
    public class ThemeColor
    {
        /// <summary>红色分量（0~255）。</summary>
        [XmlAttribute("r")]
        public byte R { get; set; }

        /// <summary>绿色分量（0~255）。</summary>
        [XmlAttribute("g")]
        public byte G { get; set; }

        /// <summary>蓝色分量（0~255）。</summary>
        [XmlAttribute("b")]
        public byte B { get; set; }

        /// <summary>透明度分量（0~255，255=不透明）。</summary>
        [XmlAttribute("a")]
        public byte A { get; set; } = 255;

        /// <summary>默认构造（供 XML 反序列化使用）。</summary>
        public ThemeColor() { }

        /// <summary>以 RGBA 分量构造颜色。</summary>
        /// <param name="r">红（0~255）。</param>
        /// <param name="g">绿（0~255）。</param>
        /// <param name="b">蓝（0~255）。</param>
        /// <param name="a">透明度（0~255，默认 255）。</param>
        public ThemeColor(byte r, byte g, byte b, byte a = 255)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        /// <summary>从 MonoGame <see cref="Color"/> 构造。</summary>
        /// <param name="color">源颜色。</param>
        public ThemeColor(Color color)
        {
            R = color.R;
            G = color.G;
            B = color.B;
            A = color.A;
        }

        /// <summary>转换为 MonoGame <see cref="Color"/>。</summary>
        public Color ToColor() => new Color(R, G, B, A);

        /// <summary>便于 C# 对象初始化器中的写法：new ThemeColor(26, 28, 36)。</summary>
        public static ThemeColor FromRgb(byte r, byte g, byte b) => new ThemeColor(r, g, b, 255);

        /// <summary>以 ARGB 顺序构造颜色（与 <see cref="Color"/> 构造参数顺序一致）。</summary>
        public static ThemeColor FromArgb(byte a, byte r, byte g, byte b) => new ThemeColor(r, g, b, a);

        // ── 隐式转换 ──

        /// <summary>ThemeColor → Color 隐式转换（null 时转换为透明色）。</summary>
        public static implicit operator Color(ThemeColor tc) => tc?.ToColor() ?? Color.Transparent;

        /// <summary>Color → ThemeColor 隐式转换。</summary>
        public static implicit operator ThemeColor(Color c) => new ThemeColor(c);

        /// <summary>格式化为十六进制字符串（不透明为 #RRGGBB，带透明度为 #AARRGGBB）。</summary>
        public override string ToString() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";
    }
}
