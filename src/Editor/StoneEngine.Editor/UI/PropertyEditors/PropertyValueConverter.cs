using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Rendering;
using StoneEngine.SceneAssets;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using NVector4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 纯值转换集中点：int 范围防溢出、字符串/数值/枚举的不变文化往返、颜色 Hex 与向量分量顺序。
    /// 不放 ImGui、不读写模型；Drawer/Binding 都只调用这里，避免各面板出现第二套口径。
    /// </summary>
    public static class PropertyValueConverter
    {
        // ---------------- 数值边界 ----------------

        /// <summary>double 范围安全转 int：NaN 回退 fallback，越界钳制，避免 double.MaxValue 裸转成 int.MinValue。</summary>
        public static int ToIntBound(double value, int fallback)
        {
            if (double.IsNaN(value)) return fallback;
            if (value <= int.MinValue) return int.MinValue;
            if (value >= int.MaxValue) return int.MaxValue;
            return (int)Math.Round(value);
        }

        /// <summary>float 旧步进口径：&lt;= 0 回退 0.1；默认 [SceneProperty].Step = 1.0 因此仍为 1.0。</summary>
        public static float ApplyRange(float step) => step <= 0f ? 0.1f : step;

        // ---------------- 不变文化字符串 ↔ 数值/布尔/枚举 ----------------

        public static string FormatInvariant(object? value) => value switch
        {
            null => string.Empty,
            bool b => b ? "true" : "false",
            float f => f.ToString("0.###", CultureInfo.InvariantCulture),
            double d => d.ToString("0.######", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };

        public static bool TryParseInt(string? text, out int value)
            => int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        public static bool TryParseLong(string? text, out long value)
            => long.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        public static bool TryParseFloat(string? text, out float value)
            => float.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        public static bool TryParseDouble(string? text, out double value)
            => double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        /// <summary>兼容 schema 的 "true"/"false"/"1"/"0" 以及中文按钮文案。</summary>
        public static bool TryParseBool(string? text, out bool value)
        {
            string t = (text ?? string.Empty).Trim();
            if (bool.TryParse(t, out value)) return true;
            if (t == "1" || string.Equals(t, "是", StringComparison.Ordinal)) { value = true; return true; }
            if (t == "0" || string.Equals(t, "否", StringComparison.Ordinal)) { value = false; return true; }
            value = false;
            return false;
        }

        /// <summary>把字符串存储值解析成强类型值（GUI/Graph schema 用）。失败返回 false。</summary>
        public static bool TryParseFromString(string? text, Type targetType, out object? value)
        {
            Type core = Nullable.GetUnderlyingType(targetType) ?? targetType;
            value = null;
            if (string.IsNullOrEmpty(text) && Nullable.GetUnderlyingType(targetType) != null) return true;
            if (core == typeof(string)) { value = text ?? string.Empty; return true; }
            if (core == typeof(bool))
            {
                if (!TryParseBool(text, out bool b)) return false;
                value = b;
                return true;
            }
            if (core == typeof(int))
            {
                if (!TryParseInt(text, out int i)) return false;
                value = i;
                return true;
            }
            if (core == typeof(long))
            {
                if (!TryParseLong(text, out long l)) return false;
                value = l;
                return true;
            }
            if (core == typeof(float))
            {
                if (!TryParseFloat(text, out float f)) return false;
                value = f;
                return true;
            }
            if (core == typeof(double))
            {
                if (!TryParseDouble(text, out double d)) return false;
                value = d;
                return true;
            }
            if (core.IsEnum)
            {
                if (string.IsNullOrWhiteSpace(text)) return false;
                if (!Enum.TryParse(core, text.Trim(), ignoreCase: true, out object? parsed)) return false;
                value = parsed;
                return true;
            }
            if (core == typeof(XnaColor))
            {
                if (!TryColorFromHexRgba(text, out XnaColor c)) return false;
                value = c;
                return true;
            }
            if (core == typeof(System.Numerics.Vector4))
            {
                if (string.IsNullOrWhiteSpace(text)) return false;
                string[] parts = text.Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length != 4) return false;
                if (!TryParseFloat(parts[0], out float x) || !TryParseFloat(parts[1], out float y)
                    || !TryParseFloat(parts[2], out float z) || !TryParseFloat(parts[3], out float w)) return false;
                value = new System.Numerics.Vector4(x, y, z, w);
                return true;
            }
            return false;
        }

        /// <summary>把强类型值转成字符串存储值（GUI/Graph schema 用）。</summary>
        public static string FormatToString(object? value, Type targetType)
        {
            Type core = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (value == null) return string.Empty;
            if (core == typeof(bool)) return (bool)value ? "true" : "false";
            if (core == typeof(float)) return ((float)value).ToString("0.###", CultureInfo.InvariantCulture);
            if (core == typeof(double)) return ((double)value).ToString("0.######", CultureInfo.InvariantCulture);
            if (core == typeof(int) || core == typeof(long))
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0";
            if (core.IsEnum) return value.ToString() ?? string.Empty;
            if (core == typeof(XnaColor)) return ColorToHexRgba((XnaColor)value);
            if (core == typeof(System.Numerics.Vector4))
            {
                var v = (System.Numerics.Vector4)value;
                return string.Join(",", v.X.ToString("0.###", CultureInfo.InvariantCulture),
                    v.Y.ToString("0.###", CultureInfo.InvariantCulture),
                    v.Z.ToString("0.###", CultureInfo.InvariantCulture),
                    v.W.ToString("0.###", CultureInfo.InvariantCulture));
            }
            return FormatInvariant(value);
        }

        // ---------------- 颜色：显式命名两种 Hex 口径，避免含义模糊的单一 ToHex ----------------

        /// <summary>XNA Color → #RRGGBBAA（场景 JSON / EngineSettings 只读现状）。</summary>
        public static string ColorToHexRgba(XnaColor c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";

        /// <summary>#RRGGBB / #RRGGBBAA → XNA Color；非法输入返回 false（黑由调用方决定是否回退）。</summary>
        public static bool TryColorFromHexRgba(string? hex, out XnaColor color)
        {
            color = XnaColor.Black;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string h = hex.Trim().TrimStart('#');
            if (h.Length != 6 && h.Length != 8) return false;
            try
            {
                byte r = Convert.ToByte(h[..2], 16);
                byte g = Convert.ToByte(h.Substring(2, 2), 16);
                byte b = Convert.ToByte(h.Substring(4, 2), 16);
                byte a = h.Length == 8 ? Convert.ToByte(h.Substring(6, 2), 16) : (byte)255;
                color = new XnaColor(r, g, b, a);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static XnaColor ColorFromHexRgba(string? hex)
            => TryColorFromHexRgba(hex, out XnaColor color) ? color : XnaColor.Black;

        /// <summary>EditorUiKit 旧口径 #AARRGGBB（迁移期若保留旧外观就用这个显式方法）。</summary>
        public static string ColorToHexLegacyAarrggbb(XnaColor c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

        public static bool TryColorFromHexLegacyAarrggbb(string? hex, out XnaColor color)
        {
            color = XnaColor.Black;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string h = hex.Trim().TrimStart('#');
            if (h.Length != 8) return false;
            try
            {
                byte a = Convert.ToByte(h[..2], 16);
                byte r = Convert.ToByte(h.Substring(2, 2), 16);
                byte g = Convert.ToByte(h.Substring(4, 2), 16);
                byte b = Convert.ToByte(h.Substring(6, 2), 16);
                color = new XnaColor(r, g, b, a);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // ---------------- 颜色 ↔ Vector4 ----------------

        public static NVector4 ColorToVector4(XnaColor c)
            => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);

        public static XnaColor Vector4ToColor(NVector4 v)
            => new(ClampByte(v.X * 255f), ClampByte(v.Y * 255f), ClampByte(v.Z * 255f), ClampByte(v.W * 255f));

        public static NVector4 XnaVector4ToNumerics(XnaVector4 v) => new(v.X, v.Y, v.Z, v.W);

        public static XnaVector4 NumericsToXnaVector4(NVector4 v) => new(v.X, v.Y, v.Z, v.W);

        private static byte ClampByte(float value)
            => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);

        // ---------------- XNA 向量/尺寸/矩形 ↔ System.Numerics / 分量 ----------------

        public static NVector2 XnaVector2ToNumerics(XnaVector2 v) => new(v.X, v.Y);
        public static XnaVector2 NumericsToXnaVector2(NVector2 v) => new(v.X, v.Y);

        public static NVector3 XnaVector3ToNumerics(XnaVector3 v) => new(v.X, v.Y, v.Z);
        public static XnaVector3 NumericsToXnaVector3(NVector3 v) => new(v.X, v.Y, v.Z);

        /// <summary>Rectangle 四分量顺序固定为 X, Y, Width, Height（第四分量不是 Z/W）。</summary>
        public static (int X, int Y, int Width, int Height) RectangleToComponents(XnaRectangle r)
            => (r.X, r.Y, r.Width, r.Height);

        public static XnaRectangle RectangleFromComponents(int x, int y, int width, int height)
            => new(x, y, width, height);

        public static (int Width, int Height) Size2ToComponents(Size2 s) => (s.Width, s.Height);
        public static Size2 Size2FromComponents(int width, int height) => new(width, height);

        public static (float Width, float Height) Size2FToComponents(Size2F s) => (s.Width, s.Height);
        public static Size2F Size2FFromComponents(float width, float height) => new(width, height);

        // ---------------- 集合/快照辅助 ----------------

        /// <summary>逐元素比较（字符串/数组/泛型列表）；其余回退 object.Equals。</summary>
        public static bool ValuesEqual(object? a, object? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a is string || b is string) return a.Equals(b);
            if (a is IEnumerable ea && b is IEnumerable eb && a is not string && b is not string)
            {
                IEnumerator ia = ea.GetEnumerator();
                IEnumerator ib = eb.GetEnumerator();
                while (true)
                {
                    bool hasA = ia.MoveNext();
                    bool hasB = ib.MoveNext();
                    if (hasA != hasB) return false;
                    if (!hasA) return true;
                    if (!ValuesEqual(ia.Current, ib.Current)) return false;
                }
            }
            return a.Equals(b);
        }

        /// <summary>只读展示文本（Inspector 口径）；各 Binding 可通过 Options.ReadOnlyFormatter 保留旧面板口径。</summary>
        public static string FormatReadOnly(object? value, Type t)
        {
            if (value == null) return "（无）";
            Type core = Nullable.GetUnderlyingType(t) ?? t;
            if (core == typeof(float)) return ((float)value).ToString("0.###", CultureInfo.InvariantCulture);
            if (core == typeof(double)) return ((double)value).ToString("0.######", CultureInfo.InvariantCulture);
            if (core == typeof(int)) return ((int)value).ToString(CultureInfo.InvariantCulture);
            if (core == typeof(long)) return ((long)value).ToString(CultureInfo.InvariantCulture);
            if (core == typeof(bool)) return (bool)value ? "是" : "否";
            if (core == typeof(string)) return string.IsNullOrEmpty((string)value) ? "（空）" : (string)value;
            if (core.IsEnum) return value.ToString() ?? string.Empty;
            if (core == typeof(XnaColor)) return ColorToHexRgba((XnaColor)value);
            if (core == typeof(XnaVector2))
            {
                var v = (XnaVector2)value;
                return $"({v.X:0.###}, {v.Y:0.###})";
            }
            if (core == typeof(XnaVector3))
            {
                var v = (XnaVector3)value;
                return $"({v.X:0.###}, {v.Y:0.###}, {v.Z:0.###})";
            }
            if (core == typeof(XnaRectangle))
            {
                var r = (XnaRectangle)value;
                return $"{r.X}, {r.Y}  {r.Width}×{r.Height}";
            }
            if (core == typeof(RenderLayer)) return ((RenderLayer)value).Name ?? string.Empty;
            if (core == typeof(Size2))
            {
                var s = (Size2)value;
                return $"{s.Width}×{s.Height}";
            }
            if (core == typeof(Size2F))
            {
                var s = (Size2F)value;
                return $"{s.Width:0.###}×{s.Height:0.###}";
            }
            return value.ToString() ?? string.Empty;
        }

        /// <summary>EngineSettings 旧只读文本口径（bool 用 true/false，矩形用逗号连写，空字符串为空）。</summary>
        public static string FormatReadOnlyEngineSettings(object? value, Type t)
        {
            Type core = Nullable.GetUnderlyingType(t) ?? t;
            if (value == null) return "（无）";
            if (core == typeof(bool)) return (bool)value ? "true" : "false";
            if (core == typeof(string)) return value as string ?? string.Empty;
            if (core == typeof(XnaRectangle))
            {
                var r = (XnaRectangle)value;
                return $"{r.X},{r.Y},{r.Width},{r.Height}";
            }
            if (core == typeof(XnaVector2))
            {
                var v = (XnaVector2)value;
                return $"{v.X:0.###}, {v.Y:0.###}";
            }
            if (core == typeof(XnaVector3))
            {
                var v = (XnaVector3)value;
                return $"{v.X:0.###}, {v.Y:0.###}, {v.Z:0.###}";
            }
            if (core == typeof(XnaColor)) return ColorToHexRgba((XnaColor)value);
            return FormatReadOnly(value, t);
        }
    }
}
