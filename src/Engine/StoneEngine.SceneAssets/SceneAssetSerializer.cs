using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using StoneEngine.Rendering;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// .scene.json 序列化器：System.Text.Json 读写 <see cref="SceneDocument"/>。
    /// 颜色以 "#RRGGBBAA" 十六进制写入（可读可 diff）；枚举以字符串写入（JsonStringEnumConverter）。
    /// </summary>
    public static class SceneAssetSerializer
    {
        /// <summary>
        /// 当前支持的格式版本。
        /// <para>
        /// v2 相对 v1 的唯一增量是可选字段 <see cref="SceneDocument.SubScenes"/>（子场景引用）——
        /// 该字段可空，因此 <b>读取 v1 文件无需任何迁移</b>。
        /// 反过来，含子场景的 v2 文件被 v1 版本的运行时打开时会被 <see cref="Deserialize"/> 的
        /// 版本门控<b>明确拒绝</b>，而不是静默丢掉整棵子场景树 —— 这正是把版本号抬到 2 的目的。
        /// </para>
        /// </summary>
        public const int CurrentFormatVersion = 2;

        /// <summary>编辑器/运行时统一的 JSON 选项（颜色/枚举转换器、忽略 null、缩进）。</summary>
        private static JsonSerializerOptions? _jsonOptions;
        /// <summary>
        /// 场景资产序列化选项。<b>懒构建</b>：首次访问时创建，随后被 System.Text.Json 冻结 ——
        /// 因此模块转换器必须在<b>首次序列化之前</b>经 <see cref="AddConverter"/> 注册。
        /// </summary>
        public static JsonSerializerOptions JsonOptions => _jsonOptions ??= CreateOptions();

        private static readonly List<System.Text.Json.Serialization.JsonConverter> _pendingConverters = new();

        private static JsonSerializerOptions CreateOptions()
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNameCaseInsensitive = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            };
            options.Converters.Add(new JsonStringEnumConverter());
            options.Converters.Add(new ColorJsonConverter());
            options.Converters.Add(new Vector2JsonConverter());
            options.Converters.Add(new Vector3JsonConverter());
            options.Converters.Add(new QuaternionJsonConverter());
            options.Converters.Add(new RectangleJsonConverter());
            options.Converters.Add(new Size2JsonConverter());
            options.Converters.Add(new Size2FJsonConverter());
            // 模块通过 AddConverter 注入的转换器（须在首次序列化前注册）
            foreach (var converter in _pendingConverters)
                options.Converters.Add(converter);
            return options;
        }

        /// <summary>从 JSON 字符串反序列化场景文档；版本不匹配抛 <see cref="InvalidOperationException"/>（含迁移提示）。</summary>
        public static SceneDocument Deserialize(string json)
        {
            var doc = JsonSerializer.Deserialize<SceneDocument>(json, JsonOptions)
                ?? throw new InvalidOperationException("[SceneAssets] 场景 JSON 反序列化结果为空。");
            if (doc.FormatVersion > CurrentFormatVersion)
                throw new InvalidOperationException(
                    $"[SceneAssets] 场景文件格式版本 v{doc.FormatVersion} 高于当前支持 v{CurrentFormatVersion}，请升级引擎后再打开。");
            // 旧格式（Nodes 列表）迁移到单 Root 模型
            doc.MigrateLegacyNodes();
            return doc;
        }

        /// <summary>把场景文档序列化为 JSON 字符串。</summary>
        /// <remarks>
        /// ★ 这里是<b>内存态</b>序列化（展开态原样输出），撤销快照/深拷贝依赖它。
        /// 磁盘形态请走 <see cref="SaveToFile"/> —— 它会先折叠模板实例。
        /// </remarks>
        public static string Serialize(SceneDocument document)
        {
            return JsonSerializer.Serialize(document, JsonOptions);
        }

        /// <summary>
        /// 保存到文件（目录不存在则自动创建）。
        /// <para>
        /// ★ 写盘前执行<b>模板折叠</b>（<see cref="NodeTemplateCodec.Deflate"/>）：
        /// 实例只留"根 + 覆盖表 + 用户附件"，模板派生节点不落盘 —— 模板始终是唯一事实源。
        /// 不修改入参。
        /// </para>
        /// </summary>
        public static void SaveToFile(SceneDocument document, string path)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            // 写盘形态：引用折叠（只留标记+覆盖+临时子节点）→ 模板折叠（只留实例根）
            SceneDocument disk = SceneDocumentCodec.Clone(document);
            SceneNodeReferenceCodec.FoldInPlace(disk);
            NodeTemplateCodec.DeflateInPlace(disk);
            WriteAtomically(path, Serialize(disk));
        }

        /// <summary>
        /// <b>原子写盘</b>：先写同目录临时文件，再原子替换目标（Windows 用 <see cref="File.Replace(string,string,string?)"/>）。
        /// <para>
        /// ★ 为什么必须原子：直接 <c>File.WriteAllText</c> 在写到一半崩溃/断电/磁盘满时会留下<b>半截 JSON</b>，
        /// 下次打开直接解析失败（数据丢失）。临时文件与目标同目录 ⇒ 同一卷，Replace 才是原子的。
        /// </para>
        /// </summary>
        public static void WriteAtomically(string path, string content)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                File.WriteAllText(temp, content);
                if (File.Exists(path))
                    File.Replace(temp, path, destinationBackupFileName: null);
                else
                    File.Move(temp, path);
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { /* 清理失败不掩盖原异常 */ }
                throw;
            }
        }

        /// <summary>
        /// 从文件加载（装载后执行<b>模板展开</b>：内存里恒为完整子树）。
        /// <para>
        /// 模板源取 <see cref="NodeTemplateSources.Default"/>（编辑器/Player 启动时设置）。
        /// 未设置时实例退化为 <c>[模板缺失]</c> 占位并产生告警 —— 不会静默消失。
        /// </para>
        /// </summary>
        public static SceneDocument LoadFromFile(string path)
            => LoadFromFile(path, null);

        /// <summary>从文件加载，并可收集展开报告（告警/实例数/占位数/孤儿覆盖）。</summary>
        public static SceneDocument LoadFromFile(string path, NodeTemplateInflateReport? report)
        {
            SceneDocument doc = Deserialize(File.ReadAllText(path));
            NodeTemplateCodec.Inflate(doc, NodeTemplateSources.Default, report);
            // ★ 跨场景引用不在这里展开：展开需要"直接父场景"的文档，只有组合图装载器（父在前）能做。
            //   在这里硬展开会因为 parentDoc=null 把所有引用当非法删掉 —— 单文件读取等于丢引用。
            return doc;
        }

        /// <summary>当前模板装载源（转发到 <see cref="NodeTemplateSources.Default"/>，便于单点设置）。</summary>
        public static INodeTemplateSource? TemplateSource
        {
            get => NodeTemplateSources.Default;
            set => NodeTemplateSources.Default = value;
        }

        /// <summary>把 JSON 值元素转换为目标 CLR 类型（供 SceneBuilder 回填组件属性；自动解包可空值类型）。</summary>
        public static object? ValueToClr(JsonElement? element, Type targetType)
        {
            if (element is not JsonElement el || el.ValueKind == JsonValueKind.Null) return null;
            Type coreType = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (coreType == typeof(Color))
                return ColorJsonConverter.Read(el);
            // RenderLayer 按名称序列化：场景 JSON 存图层名，加载时解析回已注册实例（未知名回退 Default）
            if (coreType == typeof(RenderLayer))
                return RenderLayer.ByName(el.ValueKind == JsonValueKind.String ? el.GetString() : null) ?? RenderLayer.Default;
            if (coreType.IsEnum && el.ValueKind == JsonValueKind.String)
                return Enum.Parse(coreType, el.GetString()!);
            // 其余（int/float/double/bool/string/Vector2/Vector3/Rectangle/…）走统一反序列化
            return JsonSerializer.Deserialize(el.GetRawText(), coreType, JsonOptions);
        }

        /// <summary>把 CLR 值转为 JSON 元素（供 SceneDocumentExporter 导出组件属性）。</summary>
        public static JsonElement? ValueToJson(object? value, Type propertyType)
        {
            if (value == null) return null;
            // RenderLayer 按名称序列化（与 RenderableSaveParticipant 的存档语义一致）
            if (propertyType == typeof(RenderLayer))
            {
                string name = JsonSerializer.Serialize(((RenderLayer)value).Name ?? RenderLayer.Default.Name, JsonOptions);
                using var docRl = JsonDocument.Parse(name);
                return docRl.RootElement.Clone();
            }
            // ★ 必须经「字符串」中转再 JsonDocument.Parse → Clone，绝不能直接返回
            //   JsonSerializer.SerializeToElement 的结果：
            //   SerializeToElement 内部从 ArrayPool<byte>.Shared 租用字节缓冲承载 JsonElement，
            //   并在返回前将内部 JsonDocument Dispose、把该缓冲归还池中；随后渲染后端可能从同一
            //   共享池租走这块缓冲作顶点/纹理上传。若日后对该元素 GetRawText()/反序列化（ValueToClr），
            //   会从已被渲染数据覆盖的缓冲读出垃圾，并把垃圾写回共享池，污染渲染上传缓冲 →
            //   编辑器视口偶发跌黑（自检 4.6L 序列化 TextRenderConfiguration 会确定性触发）。
            //   经 string 中转后，JsonElement 的底层缓冲来自对「不可变字符串」的解析，与共享池/
            //   渲染缓冲彻底解耦；Clone 再保证元素自包含、可安全长期持有。对所有类型都安全。
            string json = JsonSerializer.Serialize(value, propertyType, JsonOptions);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        /// <summary>
        /// 注册一个自定义转换器（幂等：同一转换器类型重复注册会被忽略）。
        /// <para>
        /// ★ 依赖方向：SceneAssets（L1.5）不能引用上层模块（L2/L3），但上层模块的某些类型
        /// 又需要进入场景资产（例如粒子渐变/曲线的关键帧）。故由<b>上层模块</b>持有转换器，
        /// 通过本方法注入 —— 而不是在这里反向引用。调用方须在首次序列化前注册。
        /// </para>
        /// </summary>
        public static void AddConverter(System.Text.Json.Serialization.JsonConverter converter)
        {
            if (converter == null) return;
            Type t = converter.GetType();
            if (_pendingConverters.Any(c => c.GetType() == t)) return;

            // ★ JsonSerializerOptions 在首次序列化后会被冻结（只读），届时再注册必然抛异常。
            //   所以这里宁可失败也要把原因说清楚，而不是让调用方收到一条难懂的运行时错误。
            if (_jsonOptions != null)
                throw new InvalidOperationException(
                    $"[SceneAssets] 转换器 {t.Name} 注册过晚：JsonSerializerOptions 已在首次序列化时冻结。" +
                    "请在宿主启动阶段（首次序列化之前）调用 AddConverter。");
            _pendingConverters.Add(converter);
        }

        /// <summary>Color → "#RRGGBBAA" 十六进制字符串（供导出/手写场景文件）。</summary>
        public static string ColorToHex(Color c) => ColorJsonConverter.ToHex(c);

        /// <summary>"#RRGGBBAA" / "#RRGGBB" 十六进制字符串 → Color（供模块自定义转换器复用，非法输入回退黑）。</summary>
        public static Color ColorFromHex(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return Color.Black;
            string h = hex.Trim().TrimStart('#');
            if (h.Length != 6 && h.Length != 8) return Color.Black;
            try
            {
                byte R = Convert.ToByte(h.Substring(0, 2), 16);
                byte G = Convert.ToByte(h.Substring(2, 2), 16);
                byte B = Convert.ToByte(h.Substring(4, 2), 16);
                byte A = h.Length == 8 ? Convert.ToByte(h.Substring(6, 2), 16) : (byte)255;
                return new Color(R, G, B, A);
            }
            catch { return Color.Black; }
        }

        /// <summary>
        /// XNA 数学类型（Vector2/Vector3/Rectangle）使用<b>公共字段</b>而非属性，
        /// System.Text.Json 默认忽略字段会把向量静默反序列化为零——故用自定义转换器，
        /// 输出紧凑数组格式（可手编可 diff），输入兼容数组与对象两种写法。
        /// </summary>
        internal sealed class Vector2JsonConverter : JsonConverter<Vector2>
        {
            public override Vector2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    float[] a = JsonSerializer.Deserialize<float[]>(ref reader, options) ?? Array.Empty<float>();
                    return a.Length >= 2 ? new Vector2(a[0], a[1]) : Vector2.Zero;
                }
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    using var doc = JsonDocument.ParseValue(ref reader);
                    var o = doc.RootElement;
                    if (o.TryGetProperty("X", out var ex) && o.TryGetProperty("Y", out var ey))
                        return new Vector2(ex.GetSingle(), ey.GetSingle());
                }
                return Vector2.Zero;
            }

            public override void Write(Utf8JsonWriter writer, Vector2 value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.X);
                writer.WriteNumberValue(value.Y);
                writer.WriteEndArray();
            }
        }

        internal sealed class Vector3JsonConverter : JsonConverter<Vector3>
        {
            public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    float[] a = JsonSerializer.Deserialize<float[]>(ref reader, options) ?? Array.Empty<float>();
                    return a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.Zero;
                }
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    using var doc = JsonDocument.ParseValue(ref reader);
                    var o = doc.RootElement;
                    if (o.TryGetProperty("X", out var ex) && o.TryGetProperty("Y", out var ey))
                    {
                        float z = o.TryGetProperty("Z", out var ez) ? ez.GetSingle() : 0f;
                        return new Vector3(ex.GetSingle(), ey.GetSingle(), z);
                    }
                }
                return Vector3.Zero;
            }

            public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.X);
                writer.WriteNumberValue(value.Y);
                writer.WriteNumberValue(value.Z);
                writer.WriteEndArray();
            }
        }

        /// <summary>
        /// Quaternion ↔ 紧凑数组 [x,y,z,w]。XNA 的四元数使用公共字段，默认序列化会丢数据
        /// （静默变成空对象，导致旋转回读恒为 0）——必须用显式转换器。
        /// </summary>
        internal sealed class QuaternionJsonConverter : JsonConverter<Quaternion>
        {
            public override Quaternion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    float[] a = JsonSerializer.Deserialize<float[]>(ref reader, options) ?? Array.Empty<float>();
                    if (a.Length >= 4) return new Quaternion(a[0], a[1], a[2], a[3]);
                    return Quaternion.Identity;
                }
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    using var doc = JsonDocument.ParseValue(ref reader);
                    var o = doc.RootElement;
                    bool hasX = o.TryGetProperty("X", out var ex);
                    bool hasY = o.TryGetProperty("Y", out var ey);
                    bool hasZ = o.TryGetProperty("Z", out var ez);
                    bool hasW = o.TryGetProperty("W", out var ew);
                    if (hasX && hasY && hasZ && hasW)
                        return new Quaternion(ex.GetSingle(), ey.GetSingle(), ez.GetSingle(), ew.GetSingle());
                    // 旧版本把四元数序列化成空对象（数据已丢），回退单位四元数（旋转 0）
                    return Quaternion.Identity;
                }
                return Quaternion.Identity;
            }

            public override void Write(Utf8JsonWriter writer, Quaternion value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.X);
                writer.WriteNumberValue(value.Y);
                writer.WriteNumberValue(value.Z);
                writer.WriteNumberValue(value.W);
                writer.WriteEndArray();
            }
        }

        /// <summary>
        /// Size2（int 宽高）↔ 紧凑数组 [w,h]。公共字段结构，必须显式转换器（与 Vector 同理）。
        /// </summary>
        internal sealed class Size2JsonConverter : JsonConverter<StoneEngine.Core.Size2>
        {
            public override StoneEngine.Core.Size2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    int[] a = JsonSerializer.Deserialize<int[]>(ref reader, options) ?? Array.Empty<int>();
                    return a.Length >= 2 ? new StoneEngine.Core.Size2(a[0], a[1]) : StoneEngine.Core.Size2.Zero;
                }
                return StoneEngine.Core.Size2.Zero;
            }

            public override void Write(Utf8JsonWriter writer, StoneEngine.Core.Size2 value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.Width);
                writer.WriteNumberValue(value.Height);
                writer.WriteEndArray();
            }
        }

        /// <summary>Size2F（float 宽高）↔ 紧凑数组 [w,h]。</summary>
        internal sealed class Size2FJsonConverter : JsonConverter<StoneEngine.Core.Size2F>
        {
            public override StoneEngine.Core.Size2F Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    float[] a = JsonSerializer.Deserialize<float[]>(ref reader, options) ?? Array.Empty<float>();
                    return a.Length >= 2 ? new StoneEngine.Core.Size2F(a[0], a[1]) : StoneEngine.Core.Size2F.Zero;
                }
                return StoneEngine.Core.Size2F.Zero;
            }

            public override void Write(Utf8JsonWriter writer, StoneEngine.Core.Size2F value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.Width);
                writer.WriteNumberValue(value.Height);
                writer.WriteEndArray();
            }
        }

        internal sealed class RectangleJsonConverter : JsonConverter<Rectangle>
        {
            public override Rectangle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    int[] a = JsonSerializer.Deserialize<int[]>(ref reader, options) ?? Array.Empty<int>();
                    return a.Length >= 4 ? new Rectangle(a[0], a[1], a[2], a[3]) : Rectangle.Empty;
                }
                return Rectangle.Empty;
            }

            public override void Write(Utf8JsonWriter writer, Rectangle value, JsonSerializerOptions options)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(value.X);
                writer.WriteNumberValue(value.Y);
                writer.WriteNumberValue(value.Width);
                writer.WriteNumberValue(value.Height);
                writer.WriteEndArray();
            }
        }

        /// <summary>Color ↔ "#RRGGBBAA" 十六进制字符串转换器。</summary>
        internal sealed class ColorJsonConverter : JsonConverter<Color>
        {
            public override Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType == JsonTokenType.String)
                    return ReadString(reader.GetString());
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    // 兼容 { "r": .., "g": .., "b": .., "a": .. }（0..255）
                    var obj = JsonSerializer.Deserialize<ColorDto>(ref reader, options) ?? new ColorDto();
                    return new Color(obj.R, obj.G, obj.B, obj.A);
                }
                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    var bytes = JsonSerializer.Deserialize<byte[]>(ref reader, options) ?? Array.Empty<byte>();
                    return bytes.Length switch
                    {
                        3 => new Color(bytes[0], bytes[1], bytes[2]),
                        4 => new Color(bytes[0], bytes[1], bytes[2], bytes[3]),
                        _ => Color.White,
                    };
                }
                return Color.White;
            }

            public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options)
            {
                writer.WriteStringValue(ToHex(value));
            }

            internal static string ToHex(Color c) =>
                $"#{c.R:x2}{c.G:x2}{c.B:x2}{c.A:x2}";

            internal static Color ReadString(string? hex)
            {
                if (string.IsNullOrEmpty(hex)) return Color.White;
                string h = hex.TrimStart('#');
                if (h.Length < 6) return Color.White;
                if (!byte.TryParse(h[..2], System.Globalization.NumberStyles.HexNumber, null, out byte r)) return Color.White;
                if (!byte.TryParse(h.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g)) return Color.White;
                if (!byte.TryParse(h.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b)) return Color.White;
                byte a = 255;
                if (h.Length >= 8 && byte.TryParse(h.Substring(6, 2), System.Globalization.NumberStyles.HexNumber, null, out byte aa))
                    a = aa;
                return new Color(r, g, b, a);
            }

            internal static Color Read(JsonElement el)
            {
                if (el.ValueKind == JsonValueKind.String) return ReadString(el.GetString());
                if (el.ValueKind == JsonValueKind.Array)
                {
                    var bytes = el.EnumerateArray().Select(e => (byte)e.GetInt32()).ToArray();
                    return bytes.Length switch
                    {
                        3 => new Color(bytes[0], bytes[1], bytes[2]),
                        4 => new Color(bytes[0], bytes[1], bytes[2], bytes[3]),
                        _ => Color.White,
                    };
                }
                return Color.White;
            }

            private sealed class ColorDto { public int R { get; set; } public int G { get; set; } public int B { get; set; } public int A { get; set; } = 255; }
        }
    }
}