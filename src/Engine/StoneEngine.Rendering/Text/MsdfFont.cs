using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// MSDF（Multi-channel Signed Distance Field）字体：字形以三通道距离场存一张图集，
    /// 着色器按屏幕空间导数算 1px 过渡带 ⇒ **任意缩放都锐利**，不需要按字号重建图集。
    /// <para>
    /// 图集由离线工具生成（msdf-bmfont-xml，见 tools/gen-msdf-font.ps1）：
    /// 输出 BMFont JSON + PNG。这里只负责解析 + 用内置 <c>msdf.mgfxo</c> 着色器绘制。
    /// </para>
    /// <para>
    /// ★ 与 <see cref="IFont"/> 的区别：SpriteBatch 必须用 MSDF 着色器 Begin，
    /// 所以绘制走本类的 <see cref="Draw"/>（调用方负责 Begin 时传 <see cref="Effect"/>）。
    /// </para>
    /// </summary>
    public sealed class MsdfFont
    {
        // ===== BMFont JSON 模型（只取用得到的字段）=====

        private sealed class JsonRoot
        {
            [JsonPropertyName("info")] public JsonInfo? Info { get; set; }
            [JsonPropertyName("common")] public JsonCommon? Common { get; set; }
            [JsonPropertyName("chars")] public List<JsonChar>? Chars { get; set; }
            [JsonPropertyName("kernings")] public List<JsonKerning>? Kernings { get; set; }
            [JsonPropertyName("pages")] public List<string>? Pages { get; set; }
        }

        private sealed class JsonInfo
        {
            [JsonPropertyName("face")] public string? Face { get; set; }
            [JsonPropertyName("size")] public float Size { get; set; }
            [JsonPropertyName("padding")] public List<int>? Padding { get; set; }
        }

        private sealed class JsonCommon
        {
            [JsonPropertyName("lineHeight")] public float LineHeight { get; set; }
            [JsonPropertyName("base")] public float Base { get; set; }
            [JsonPropertyName("scaleW")] public int ScaleW { get; set; }
            [JsonPropertyName("scaleH")] public int ScaleH { get; set; }
        }

        private sealed class JsonChar
        {
            [JsonPropertyName("id")] public int Id { get; set; }
            [JsonPropertyName("x")] public int X { get; set; }
            [JsonPropertyName("y")] public int Y { get; set; }
            [JsonPropertyName("width")] public int Width { get; set; }
            [JsonPropertyName("height")] public int Height { get; set; }
            [JsonPropertyName("xoffset")] public float XOffset { get; set; }
            [JsonPropertyName("yoffset")] public float YOffset { get; set; }
            [JsonPropertyName("xadvance")] public float XAdvance { get; set; }
            [JsonPropertyName("page")] public int Page { get; set; }
        }

        private sealed class JsonKerning
        {
            [JsonPropertyName("first")] public int First { get; set; }
            [JsonPropertyName("second")] public int Second { get; set; }
            [JsonPropertyName("amount")] public float Amount { get; set; }
        }

        private readonly struct Glyph
        {
            public readonly Rectangle Source;
            public readonly int Page;
            public readonly float XOffset;
            public readonly float YOffset;
            public readonly float XAdvance;

            public Glyph(Rectangle source, int page, float xOffset, float yOffset, float xAdvance)
            {
                Source = source;
                Page = page;
                XOffset = xOffset;
                YOffset = yOffset;
                XAdvance = xAdvance;
            }
        }

        // ===== 数据 =====

        private readonly Dictionary<int, Glyph> _glyphs = new();
        private readonly Dictionary<long, float> _kernings = new();

        /// <summary>图集纹理（MSDF：RGB 三通道各存一条边的距离）。</summary>
        public Texture2D[] Atlases { get; private set; } = Array.Empty<Texture2D>();

        /// <summary>第一页图集（单页字体即全部）。</summary>
        public Texture2D Atlas => Atlases.Length > 0 ? Atlases[0] : null!;

        /// <summary>生成图集时的字号（度量基准）。</summary>
        public float BaseSize { get; private set; } = 42f;

        /// <summary>图集每字形上方的 padding（atlas 像素，来自 info.padding[1]）。</summary>
        public float PaddingTop { get; private set; }

        /// <summary>行高（以 <see cref="BaseSize"/> 为基准的设计像素）。</summary>
        public float LineHeight { get; private set; }

        /// <summary>字形名（用于日志/诊断）。</summary>
        public string FaceName { get; private set; } = "msdf";

        private MsdfFont() { }

        /// <summary>从 BMFont JSON + PNG 图集加载。</summary>
        public static MsdfFont Load(GraphicsDevice device, string jsonPath, string? pngPath = null)
        {
            if (!File.Exists(jsonPath))
                throw new FileNotFoundException("MSDF 字体描述缺失：" + jsonPath);

            string json = File.ReadAllText(jsonPath);
            JsonRoot root = JsonSerializer.Deserialize<JsonRoot>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                NumberHandling = JsonNumberHandling.AllowReadingFromString,
            }) ?? throw new InvalidDataException("MSDF 字体描述解析失败：" + jsonPath);

            string dir = Path.GetDirectoryName(jsonPath) ?? ".";
            // 多页：pages 里列了文件名就用它们；单页（pages 缺失）按 <json名>.png 推断。
            List<string> pageNames = root.Pages is { Count: > 0 }
                ? root.Pages
                : new List<string> { Path.GetFileNameWithoutExtension(jsonPath) + ".png" };
            if (pngPath != null) pageNames = new List<string> { pngPath };

            var font = new MsdfFont
            {
                FaceName = root.Info?.Face ?? Path.GetFileNameWithoutExtension(jsonPath),
                BaseSize = root.Info?.Size > 0 ? root.Info!.Size : 42f,
                LineHeight = root.Common?.LineHeight > 0 ? root.Common!.LineHeight : 42f,
                PaddingTop = root.Info?.Padding is { Count: >= 2 } pad ? pad[1] : 0f,
            };

            var atlases = new Texture2D[pageNames.Count];
            for (int p = 0; p < pageNames.Count; p++)
            {
                string texturePath = Path.IsPathRooted(pageNames[p]) ? pageNames[p] : Path.Combine(dir, pageNames[p]);
                if (!File.Exists(texturePath))
                    throw new FileNotFoundException("MSDF 图集缺失：" + texturePath);
                using FileStream fs = File.OpenRead(texturePath);
                atlases[p] = Texture2D.FromStream(device, fs);
            }
            font.Atlases = atlases;

            foreach (JsonChar c in root.Chars ?? new List<JsonChar>())
            {
                var rect = new Rectangle(c.X, c.Y, Math.Max(0, c.Width), Math.Max(0, c.Height));
                font._glyphs[c.Id] = new Glyph(rect, Math.Clamp(c.Page, 0, atlases.Length - 1), c.XOffset, c.YOffset, c.XAdvance);
            }
            foreach (JsonKerning k in root.Kernings ?? new List<JsonKerning>())
                font._kernings[((long)k.First << 32) | (uint)k.Second] = k.Amount;

            return font;
        }

        /// <summary>
        /// 字形墨迹顶部相对行顶的偏移（**基准字号/图集像素**，含 padding）。
        /// 与位图字体的 <see cref="IFont.MeasureInkTop"/> 相减即为 MSDF 需要的垂直基线修正量。
        /// </summary>
        public float InkTopAtBase(char ch)
            => _glyphs.TryGetValue(ch, out Glyph g) ? g.YOffset + PaddingTop : 0f;
        /// <summary>图集里是否有该字符（缺字回退判定用）。</summary>
        public bool HasGlyph(char ch) => _glyphs.ContainsKey(ch);

        /// <summary>返回第一个缺字（没有则 '\0'），供缺字回退与日志使用。</summary>
        public char FirstMissingGlyph(string? text)
        {
            if (string.IsNullOrEmpty(text)) return '\0';
            foreach (char ch in text)
            {
                if (ch == '\n' || ch == ' ' || ch == '\t' || ch == '\r') continue;
                if (!_glyphs.ContainsKey(ch)) return ch;
            }
            return '\0';
        }

        /// <summary>按 <paramref name="pixelSize"/> 量测文本宽度（设计像素）。</summary>
        public Vector2 Measure(string text, float pixelSize)
        {
            float scale = pixelSize / MathF.Max(1f, BaseSize);
            float width = 0f, maxWidth = 0f;
            int lines = 1;
            int prev = -1;
            foreach (char ch in text ?? string.Empty)
            {
                if (ch == '\n')
                {
                    maxWidth = MathF.Max(maxWidth, width);
                    width = 0f;
                    lines++;
                    prev = -1;
                    continue;
                }
                if (!_glyphs.TryGetValue(ch, out Glyph g)) continue;
                if (prev >= 0 && _kernings.TryGetValue(((long)prev << 32) | (uint)ch, out float kern))
                    width += kern * scale;
                width += g.XAdvance * scale;
                prev = ch;
            }
            maxWidth = MathF.Max(maxWidth, width);
            return new Vector2(maxWidth, LineHeight * scale * lines);
        }

        /// <summary>
        /// 绘制文本。<paramref name="position"/> = 文本左上角（设计像素）。
        /// <para>调用方必须已用 MSDF 着色器 Begin（见 <see cref="CreateEffect"/>），否则字形会显示成彩色噪声。</para>
        /// </summary>
        public void Draw(SpriteBatch batch, string text, Vector2 position, float pixelSize, Color color)
            => Draw(batch, text, position, pixelSize, pixelSize, color);

        /// <summary>
        /// 绘制文本（宽/高可分别指定）。GUI 里用"宽度对齐位图排版、高度对齐位图行框"的组合，
        /// 避免两种字体 em/行高的细微差异导致文字变大或上下错位。
        /// </summary>
        public void Draw(SpriteBatch batch, string text, Vector2 position, float pixelWidth, float pixelHeight, Color color)
        {
            if (text == null || text.Length == 0) return;
            float scaleX = pixelWidth / MathF.Max(1f, BaseSize);
            float scale = scaleX;
            float scaleY = pixelHeight / MathF.Max(1f, BaseSize);
            Vector2 pen = position;
            int prev = -1;

            foreach (char ch in text)
            {
                if (ch == '\n')
                {
                    pen.X = position.X;
                    pen.Y += LineHeight * scaleY;
                    prev = -1;
                    continue;
                }
                if (!_glyphs.TryGetValue(ch, out Glyph g)) continue;
                if (prev >= 0 && _kernings.TryGetValue(((long)prev << 32) | (uint)ch, out float kern))
                    pen.X += kern * scale;

                if (g.Source.Width > 0 && g.Source.Height > 0)
                {
                    var dest = new Rectangle(
                        (int)MathF.Round(pen.X + g.XOffset * scale),
                        (int)MathF.Round(pen.Y + g.YOffset * scaleY),
                        Math.Max(1, (int)MathF.Round(g.Source.Width * scaleX)),
                        Math.Max(1, (int)MathF.Round(g.Source.Height * scaleY)));
                    Texture2D page = Atlases[Math.Clamp(g.Page, 0, Atlases.Length - 1)];
                    batch.Draw(page, dest, g.Source, color);
                }
                pen.X += g.XAdvance * scale;
                prev = ch;
            }
        }

        /// <summary>创建 MSDF 着色器实例（每次 Begin 用同一实例即可；参数在 Apply 时设置）。</summary>
        public static Effect CreateEffect(GraphicsDevice device)
        {
            byte[] bytes = global::ResourceHelper.LoadBytes("res:StoneEngine.Rendering.shaders_sources.msdf.mgfxo");
            return new Effect(device, bytes);
        }
    }
}
