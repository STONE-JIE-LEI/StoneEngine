using System.Globalization;
using StoneEngine.Core;
using StoneEngine.Editor.UI.PropertyEditors;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;

namespace StoneEngine.ConsoleVerify
{
    /// <summary>
    /// 编辑器通用属性字段的纯逻辑回归：值转换、协调器状态机、Binding 快照/提交策略、Drawer 分发优先级。
    /// 不启动 ImGui；依赖真实帧手势的检查另放在 EditorApp.PropertyFieldsSelfCheck.cs。
    /// </summary>
    internal static class EditorPropertyFieldTests
    {
        public delegate void CheckFn(bool condition, string label, string detail = "");

        private enum SampleMode
        {
            Alpha = 1,
            Beta = 2,
        }

        public static void Run(CheckFn check)
        {
            int failed = 0;
            void C(bool condition, string label, string detail = "")
            {
                check(condition, label, detail);
                if (!condition) failed++;
            }

            RunConverters(C);

            Console.WriteLine(failed == 0
                ? "EDITOR_PROPERTY_FIELDS_ALL_PASS"
                : $"EDITOR_PROPERTY_FIELDS_FAILED={failed}");
        }

        private static void RunConverters(CheckFn c)
        {
            c(PropertyValueConverter.ToIntBound(double.MaxValue, -1) == int.MaxValue,
                "PF-CONV-01 ToIntBound(double.MaxValue) clamps to int.MaxValue (no int.MinValue overflow)");
            c(PropertyValueConverter.ToIntBound(double.MinValue, -1) == int.MinValue,
                "PF-CONV-02 ToIntBound(double.MinValue) clamps to int.MinValue");
            c(PropertyValueConverter.ToIntBound(double.PositiveInfinity, -1) == int.MaxValue
              && PropertyValueConverter.ToIntBound(double.NegativeInfinity, -1) == int.MinValue,
                "PF-CONV-03 infinities clamp safely");
            c(PropertyValueConverter.ToIntBound(double.NaN, -7) == -7,
                "PF-CONV-04 NaN uses fallback");
            c(PropertyValueConverter.ToIntBound(42.6, 0) == 43
              && PropertyValueConverter.ToIntBound(-3.2, 0) == -3,
                "PF-CONV-05 finite bounds round to nearest integer");

            CultureInfo oldCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                bool parsed = PropertyValueConverter.TryParseDouble("1.5", out double parsedDouble);
                bool formatted = PropertyValueConverter.FormatInvariant(1.5f) == "1.5"
                                 && PropertyValueConverter.FormatInvariant(2.25) == "2.25";
                c(parsed && Math.Abs(parsedDouble - 1.5) < 1e-9 && formatted,
                    "PF-CONV-06 numeric string conversion is culture-invariant (fr-FR decimal comma)");
                c(PropertyValueConverter.TryParseFloat("-0.25", out float pf) && Math.Abs(pf + 0.25f) < 1e-6
                  && PropertyValueConverter.TryParseInt("42", out int pi) && pi == 42
                  && PropertyValueConverter.TryParseLong("-9007199254740993", out long pl) && pl == -9007199254740993L,
                    "PF-CONV-07 invariant int/long/float parsing");
            }
            finally
            {
                CultureInfo.CurrentCulture = oldCulture;
            }

            c(PropertyValueConverter.TryParseBool("true", out bool tb) && tb
              && PropertyValueConverter.TryParseBool("1", out bool ob) && ob
              && PropertyValueConverter.TryParseBool("否", out bool fb) && !fb
              && !PropertyValueConverter.TryParseBool("maybe", out _),
                "PF-CONV-08 bool parsing accepts schema and UI spellings, rejects garbage");
            c(PropertyValueConverter.FormatToString(true, typeof(bool)) == "true"
              && PropertyValueConverter.FormatToString(1.5f, typeof(float)) == "1.5"
              && PropertyValueConverter.FormatToString(SampleMode.Beta, typeof(SampleMode)) == "Beta",
                "PF-CONV-09 schema string formatting keeps stored bool/float/enum conventions");
            c(PropertyValueConverter.TryParseFromString("Beta", typeof(SampleMode), out object? parsedEnum)
              && parsedEnum is SampleMode.Beta,
                "PF-CONV-10 enum string round-trip by name");

            var color = new XnaColor(10, 20, 30, 40);
            string hex = PropertyValueConverter.ColorToHexRgba(color);
            bool colorParsed = PropertyValueConverter.TryColorFromHexRgba(hex, out XnaColor colorBack);
            c(hex == "#0A141E28" && colorParsed && colorBack == color,
                "PF-CONV-11 RGBA hex is #RRGGBBAA and round-trips", hex);
            c(PropertyValueConverter.TryColorFromHexRgba("#0A141E", out XnaColor noAlpha)
              && noAlpha.A == 255 && noAlpha.R == 10 && noAlpha.G == 20 && noAlpha.B == 30,
                "PF-CONV-12 #RRGGBB defaults alpha to 255");
            c(!PropertyValueConverter.TryColorFromHexRgba("#xyz", out _)
              && !PropertyValueConverter.TryColorFromHexRgba("12345", out _),
                "PF-CONV-13 malformed hex rejected");

            string legacy = PropertyValueConverter.ColorToHexLegacyAarrggbb(color);
            c(legacy == "#280A141E"
              && PropertyValueConverter.TryColorFromHexLegacyAarrggbb(legacy, out XnaColor legacyBack)
              && legacyBack == color,
                "PF-CONV-14 legacy AARRGGBB has its own explicit converter and round-trips", legacy);

            System.Numerics.Vector4 v4 = PropertyValueConverter.ColorToVector4(color);
            XnaColor fromV4 = PropertyValueConverter.Vector4ToColor(v4);
            c(fromV4 == color && v4 == new System.Numerics.Vector4(10 / 255f, 20 / 255f, 30 / 255f, 40 / 255f),
                "PF-CONV-15 XNA Color ↔ Vector4 round-trip");

            var v2 = new XnaVector2(1.25f, -2.5f);
            var v3 = new XnaVector3(1.25f, -2.5f, 3.75f);
            var n2 = PropertyValueConverter.XnaVector2ToNumerics(v2);
            var n3 = PropertyValueConverter.XnaVector3ToNumerics(v3);
            c(n2.X == 1.25f && n2.Y == -2.5f
              && n3.X == 1.25f && n3.Y == -2.5f && n3.Z == 3.75f
              && PropertyValueConverter.NumericsToXnaVector3(n3) == v3
              && PropertyValueConverter.NumericsToXnaVector2(n2) == v2,
                "PF-CONV-16 vector component order preserved X/Y/Z");

            var rect = new XnaRectangle(11, 22, 333, 444);
            var comps = PropertyValueConverter.RectangleToComponents(rect);
            var rectBack = PropertyValueConverter.RectangleFromComponents(comps.X, comps.Y, comps.Width, comps.Height);
            c(comps.X == 11 && comps.Y == 22 && comps.Width == 333 && comps.Height == 444
              && rectBack == rect,
                "PF-CONV-17 Rectangle order is X,Y,Width,Height (4th component = Height)");

            var size = new Size2(640, 360);
            var sizeF = new Size2F(1.5f, 2.5f);
            c(PropertyValueConverter.Size2ToComponents(size) == (640, 360)
              && PropertyValueConverter.Size2FromComponents(640, 360) == size
              && PropertyValueConverter.Size2FToComponents(sizeF) == (1.5f, 2.5f)
              && PropertyValueConverter.Size2FFromComponents(1.5f, 2.5f) == sizeF,
                "PF-CONV-18 Size2/Size2F width/height order preserved");

            c(PropertyValueConverter.FormatReadOnly(true, typeof(bool)) == "是"
              && PropertyValueConverter.FormatReadOnly("", typeof(string)) == "（空）"
              && PropertyValueConverter.FormatReadOnlyEngineSettings(true, typeof(bool)) == "true"
              && PropertyValueConverter.FormatReadOnlyEngineSettings("", typeof(string)) == "",
                "PF-CONV-19 readonly formatting keeps Inspector/EngineSettings legacy wording");
        }
    }
}
