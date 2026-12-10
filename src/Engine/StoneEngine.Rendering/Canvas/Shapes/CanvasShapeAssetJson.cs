using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// <c>.cvsh</c> 画布矢量内容资产的手写 JSON 读写。
    /// <para>
    /// 约定与 <c>.asm</c> / <c>.gui</c> 一致：首行 <c>version</c>、camelCase、<b>缺省字段不写</b>、
    /// 读取<b>宽容</b>（未知 kind / 未知字段 / 高版本 / 缺 id 都只告警不失败）。
    /// </para>
    /// <para>
    /// 为什么不走 <c>[SceneProperty]</c> 反射序列化：图元是多态的（抽象基类 + 多种派生），
    /// 而场景属性序列化明确拒绝抽象/接口类型，也无法表达"每图元不同字段"。
    /// </para>
    /// </summary>
    public static class CanvasShapeAssetJson
    {
        private static readonly JsonWriterOptions WriterOptions = new()
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        #region 写

        /// <summary>序列化资产为 JSON 文本。</summary>
        /// <param name="asset">画布资产。</param>
        /// <param name="indented">是否缩进（默认 true，便于 diff/手改）。</param>
        public static string ToJson(CanvasShapeAsset asset, bool indented = true)
        {
            if (asset == null) throw new ArgumentNullException(nameof(asset));

            using var stream = new MemoryStream(1024);
            var options = indented ? WriterOptions : new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            using (var writer = new Utf8JsonWriter(stream, options))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", CanvasShapeAsset.CurrentVersion);
                if (!string.IsNullOrEmpty(asset.Name)) writer.WriteString("name", asset.Name);
                if (asset.DesignSize.HasValue)
                {
                    if (asset.NineSliceRules.Count > 0)
                    {
                        writer.WriteStartObject("textureNineSlice");
                        foreach (var pair in asset.NineSliceRules)
                        {
                            writer.WriteStartArray(pair.Key);
                            writer.WriteNumberValue(pair.Value.Left);
                            writer.WriteNumberValue(pair.Value.Top);
                            writer.WriteNumberValue(pair.Value.Right);
                            writer.WriteNumberValue(pair.Value.Bottom);
                            writer.WriteEndArray();
                        }
                        writer.WriteEndObject();
                    }

                    writer.WritePropertyName("designSize");
                    WriteVector(writer, asset.DesignSize.Value);
                }
                // 缺省（深灰）不写：旧档读出默认值，新档只在用户改过时才多一个字段
                if (asset.BackgroundColor != new Color(32, 32, 36, 255))
                {
                    writer.WritePropertyName("background");
                    WriteColor(writer, asset.BackgroundColor);
                }

                writer.WriteStartArray("layers");
                foreach (var layer in asset.Layers)
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", layer.Name);
                    if (!layer.Visible) writer.WriteBoolean("visible", false);
                    if (layer.Locked) writer.WriteBoolean("locked", true);
                    writer.WriteStartArray("shapes");
                    foreach (var shape in layer.Shapes) WriteShape(writer, shape);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();

                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void WriteShape(Utf8JsonWriter w, CanvasShape shape)
        {
            w.WriteStartObject();
            w.WriteString("kind", KindOf(shape));
            w.WriteString("id", shape.Id);
            if (!string.IsNullOrEmpty(shape.Name)) w.WriteString("name", shape.Name);
            if (!shape.Visible) w.WriteBoolean("visible", false);
            if (shape.Color != Color.White) { w.WritePropertyName("color"); WriteColor(w, shape.Color); }
            if (shape.LayerDepth != 0f) w.WriteNumber("layerDepth", shape.LayerDepth);
            if (shape.Locked) w.WriteBoolean("locked", true);
            if (!string.IsNullOrEmpty(shape.GroupId)) w.WriteString("group", shape.GroupId);
            if (MathF.Abs(shape.Rotation) > 0.001f) w.WriteNumber("rot", shape.Rotation);

            switch (shape)
            {
                case CanvasLineCommand line:
                    w.WriteNumber("x1", line.Start.X);
                    w.WriteNumber("y1", line.Start.Y);
                    w.WriteNumber("x2", line.End.X);
                    w.WriteNumber("y2", line.End.Y);
                    WriteThickness(w, line.Thickness);
                    break;

                case CanvasRectangleCommand rect:
                    w.WriteNumber("x", rect.Rect.X);
                    w.WriteNumber("y", rect.Rect.Y);
                    w.WriteNumber("w", rect.Rect.Width);
                    w.WriteNumber("h", rect.Rect.Height);
                    if (rect.Filled) w.WriteBoolean("filled", true);
                    WriteThickness(w, rect.Thickness);
                    break;

                case CanvasCircleCommand circle:
                    w.WriteNumber("x", circle.Center.X);
                    w.WriteNumber("y", circle.Center.Y);
                    w.WriteNumber("radius", circle.Radius);
                    if (circle.Filled) w.WriteBoolean("filled", true);
                    WriteThickness(w, circle.Thickness);
                    if (circle.Segments != 32) w.WriteNumber("segments", circle.Segments);
                    break;

                case CanvasCurveCommand curve:
                    WritePoints(w, curve.Points);
                    if (Math.Abs(curve.Tension - 0.5f) > 1e-6f) w.WriteNumber("tension", curve.Tension);
                    WriteThickness(w, curve.Thickness);
                    break;

                case CanvasPolylineCommand polyline:
                    WritePoints(w, polyline.Points);
                    WriteThickness(w, polyline.Thickness);
                    break;

                case CanvasEllipseCommand ellipse:
                    w.WriteNumber("x", ellipse.Center.X);
                    w.WriteNumber("y", ellipse.Center.Y);
                    w.WriteNumber("rx", ellipse.RadiusX);
                    w.WriteNumber("ry", ellipse.RadiusY);
                    if (ellipse.Filled) w.WriteBoolean("filled", true);
                    WriteThickness(w, ellipse.Thickness);
                    break;

                case CanvasPolygonCommand polygon:
                    WritePoints(w, polygon.Points);
                    if (polygon.Filled) w.WriteBoolean("filled", true);
                    WriteThickness(w, polygon.Thickness);
                    break;

                case CanvasRoundedRectangleCommand rounded:
                    w.WriteNumber("x", rounded.Rect.X);
                    w.WriteNumber("y", rounded.Rect.Y);
                    w.WriteNumber("w", rounded.Rect.Width);
                    w.WriteNumber("h", rounded.Rect.Height);
                    if (Math.Abs(rounded.CornerRadius - 8f) > 1e-6f) w.WriteNumber("radius", rounded.CornerRadius);
                    if (rounded.Filled) w.WriteBoolean("filled", true);
                    WriteThickness(w, rounded.Thickness);
                    break;

                case CanvasArcCommand arc:
                    w.WriteNumber("x", arc.Center.X);
                    w.WriteNumber("y", arc.Center.Y);
                    w.WriteNumber("rx", arc.Radius.X);
                    w.WriteNumber("ry", arc.Radius.Y);
                    w.WriteNumber("start", arc.StartAngle);
                    w.WriteNumber("sweep", arc.SweepAngle);
                    WriteThickness(w, arc.Thickness);
                    break;

                case CanvasSectorCommand sector:
                    w.WriteNumber("x", sector.Center.X);
                    w.WriteNumber("y", sector.Center.Y);
                    w.WriteNumber("radius", sector.Radius);
                    if (sector.InnerRadius > 0f) w.WriteNumber("innerRadius", sector.InnerRadius);
                    w.WriteNumber("start", sector.StartAngle);
                    w.WriteNumber("sweep", sector.SweepAngle);
                    if (!sector.Filled) w.WriteBoolean("filled", false);
                    WriteThickness(w, sector.Thickness);
                    if (sector.Segments > 0) w.WriteNumber("segments", sector.Segments);
                    break;

                case CanvasBezierCommand bezier:
                    WritePoints(w, bezier.ControlPoints);
                    WriteThickness(w, bezier.Thickness);
                    break;

                case CanvasImageCommand image:
                    if (!string.IsNullOrEmpty(image.TextureName)) w.WriteString("texture", image.TextureName);
                    w.WriteNumber("x", image.Destination.X);
                    w.WriteNumber("y", image.Destination.Y);
                    w.WriteNumber("w", image.Destination.Width);
                    w.WriteNumber("h", image.Destination.Height);
                    if (image.SourceRect is { } src)
                    {
                        w.WriteNumber("srcX", src.X); w.WriteNumber("srcY", src.Y);
                        w.WriteNumber("srcW", src.Width); w.WriteNumber("srcH", src.Height);
                    }
                    if (Math.Abs(image.TextureRotation) > 1e-6f) w.WriteNumber("rotation", image.TextureRotation);
                    if (image.Origin != Vector2.Zero)
                    {
                        w.WriteNumber("ox", image.Origin.X);
                        w.WriteNumber("oy", image.Origin.Y);
                    }
                    if (image.Effects != SpriteEffects.None)
                        w.WriteString("effects", image.Effects == SpriteEffects.FlipHorizontally ? "flipH"
                            : image.Effects == SpriteEffects.FlipVertically ? "flipV" : "flipBoth");
                    // 九宫格是**纹理的绘制规则**（不是独立图元）：只写非零四边/非默认中央模式
                    if (!image.NineSlice.IsZero)
                    {
                        w.WriteNumber("left", image.NineSlice.Left);
                        w.WriteNumber("top", image.NineSlice.Top);
                        w.WriteNumber("right", image.NineSlice.Right);
                        w.WriteNumber("bottom", image.NineSlice.Bottom);
                        if (image.NineSliceCenter != NineSliceCenterMode.Stretch)
                            w.WriteString("center", image.NineSliceCenter.ToString());
                    }
                    break;

                case CanvasTextCommand text:
                    w.WriteString("text", text.Text);
                    w.WriteNumber("x", text.Position.X);
                    w.WriteNumber("y", text.Position.Y);
                    if (!string.IsNullOrEmpty(text.FontAssetName)) w.WriteString("font", text.FontAssetName);
                    if (Math.Abs(text.FontSize - 16f) > 1e-6f) w.WriteNumber("size", text.FontSize);
                    break;
            }

            w.WriteEndObject();
        }

        private static void WriteThickness(Utf8JsonWriter w, float thickness)
        {
            if (Math.Abs(thickness - 1f) > 1e-6f) w.WriteNumber("thickness", thickness);
        }

        private static void WritePoints(Utf8JsonWriter w, Vector2[] points)
        {
            w.WriteStartArray("points");
            foreach (var p in points) { w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); }
            w.WriteEndArray();
        }

        private static void WriteVector(Utf8JsonWriter w, Vector2 v)
        {
            w.WriteStartArray();
            w.WriteNumberValue(v.X);
            w.WriteNumberValue(v.Y);
            w.WriteEndArray();
        }

        private static void WriteColor(Utf8JsonWriter w, Color c)
        {
            w.WriteStartArray();
            w.WriteNumberValue(c.R);
            w.WriteNumberValue(c.G);
            w.WriteNumberValue(c.B);
            w.WriteNumberValue(c.A);
            w.WriteEndArray();
        }

        private static string KindOf(CanvasShape shape) => shape switch
        {
            CanvasLineCommand => "line",
            CanvasRectangleCommand => "rect",
            CanvasCircleCommand => "circle",
            CanvasCurveCommand => "curve",
            CanvasPolylineCommand => "polyline",
            CanvasEllipseCommand => "ellipse",
            CanvasPolygonCommand => "polygon",
            CanvasTextCommand => "text",
            CanvasRoundedRectangleCommand => "roundedRect",
            CanvasArcCommand => "arc",
            CanvasBezierCommand => "bezier",
            CanvasSectorCommand => "sector",
            CanvasImageCommand => "image",
            _ => "unknown",
        };

        #endregion

        #region 读

        /// <summary>
        /// 解析资产 JSON。任何结构错误都只产生告警并跳过对应条目，<b>不抛异常</b>；
        /// 顶层不是合法 JSON 对象时返回 null。
        /// </summary>
        /// <param name="json">JSON 文本。</param>
        /// <param name="fallbackName">资产未声明 name 时使用的名字。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static CanvasShapeAsset? Load(string json, string fallbackName, out List<string> warnings)
        {
            warnings = new List<string>();
            if (string.IsNullOrWhiteSpace(json)) { warnings.Add("[Canvas] 资产内容为空"); return null; }

            JsonDocument doc;
            try { doc = JsonDocument.Parse(json); }
            catch (JsonException ex) { warnings.Add("[Canvas] JSON 解析失败：" + ex.Message); return null; }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) { warnings.Add("[Canvas] 根节点不是对象"); return null; }

                var asset = new CanvasShapeAsset();

                int version = ReadInt(root, "version", CanvasShapeAsset.CurrentVersion);
                if (version > CanvasShapeAsset.CurrentVersion)
                    warnings.Add($"[Canvas] 资产版本 {version} 高于当前 {CanvasShapeAsset.CurrentVersion}，按当前格式尽力读取");

                asset.Name = ReadString(root, "name") ?? fallbackName;

                if (root.TryGetProperty("textureNineSlice", out var rules) && rules.ValueKind == JsonValueKind.Object)
                {
                    foreach (var pair in rules.EnumerateObject())
                    {
                        if (pair.Value.ValueKind != JsonValueKind.Array) continue;
                        int n = 0;
                        int[] v = new int[4];
                        foreach (var item in pair.Value.EnumerateArray())
                        {
                            if (n < 4) v[n] = (int)item.GetDouble();
                            n++;
                        }
                        if (n == 4)
                            asset.NineSliceRules[pair.Name] = new NineSliceBorder(v[0], v[1], v[2], v[3]);
                    }
                }

                if (root.TryGetProperty("designSize", out var ds) && TryReadVector(ds, out var design))
                    asset.DesignSize = design;

                if (root.TryGetProperty("background", out _) && ReadColor(root, "background") is { } background)
                    asset.BackgroundColor = background;

                if (!root.TryGetProperty("layers", out var layers) || layers.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add("[Canvas] 缺少 layers 数组，按空资产处理");
                    asset.Layers.Add(new CanvasShapeLayer());
                    return asset;
                }

                foreach (var layerEl in layers.EnumerateArray())
                {
                    if (layerEl.ValueKind != JsonValueKind.Object) { warnings.Add("[Canvas] 图层不是对象，已跳过"); continue; }
                    var layer = new CanvasShapeLayer
                    {
                        Name = ReadString(layerEl, "name") ?? "Layer",
                        Visible = ReadBool(layerEl, "visible", true),
                        Locked = ReadBool(layerEl, "locked", false),
                    };

                    if (layerEl.TryGetProperty("shapes", out var shapes) && shapes.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var shapeEl in shapes.EnumerateArray())
                        {
                            var shape = ReadShape(shapeEl, warnings);
                            if (shape != null) layer.Shapes.Add(shape);
                        }
                    }
                    asset.Layers.Add(layer);
                }

                if (asset.Layers.Count == 0) asset.Layers.Add(new CanvasShapeLayer());

                // ★ v3 坐标系变更：v2 及更早是"左上角基准"，v3 改为"中心基准"（与 Sprite 的 pivot 一致）。
                //   迁移方式：把全部图元整体平移 -center，视觉位置不变；保存后写 version=3，不会重复迁移。
                if (version < 3) CenterShapes(asset, version, warnings);

                return asset;
            }
        }

        private static CanvasShape? ReadShape(JsonElement el, List<string> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object) { warnings.Add("[Canvas] 图元不是对象，已跳过"); return null; }

            string kind = ReadString(el, "kind") ?? string.Empty;
            CanvasShape? shape = kind switch
            {
                "line" => new CanvasLineCommand
                {
                    Start = new Vector2(ReadFloat(el, "x1"), ReadFloat(el, "y1")),
                    End = new Vector2(ReadFloat(el, "x2"), ReadFloat(el, "y2")),
                    Thickness = ReadFloat(el, "thickness", 1f),
                },
                "rect" => new CanvasRectangleCommand
                {
                    Rect = new StoneEngine.Core.RectangleF(
                        ReadFloat(el, "x"), ReadFloat(el, "y"), ReadFloat(el, "w"), ReadFloat(el, "h")),
                    Filled = ReadBool(el, "filled", false),
                    Thickness = ReadFloat(el, "thickness", 1f),
                },
                "circle" => new CanvasCircleCommand
                {
                    Center = new Vector2(ReadFloat(el, "x"), ReadFloat(el, "y")),
                    Radius = ReadFloat(el, "radius", 16f),
                    Filled = ReadBool(el, "filled", false),
                    Thickness = ReadFloat(el, "thickness", 1f),
                    Segments = ReadInt(el, "segments", 32),
                },
                "curve" => new CanvasCurveCommand
                {
                    Points = ReadPoints(el, warnings),
                    Tension = ReadFloat(el, "tension", 0.5f),
                    Thickness = ReadFloat(el, "thickness", 1f),
                },
                "polyline" => new CanvasPolylineCommand
                {
                    Points = ReadPoints(el, warnings),
                    Thickness = ReadFloat(el, "thickness", 1f),
                },
                "ellipse" => new CanvasEllipseCommand
                {
                    Center = new Vector2(ReadFloat(el, "x"), ReadFloat(el, "y")),
                    RadiusX = ReadFloat(el, "rx", 24f),
                    RadiusY = ReadFloat(el, "ry", 16f),
                    Filled = ReadBool(el, "filled", false),
                    Thickness = ReadFloat(el, "thickness", 1f),
                },
                "polygon" => new CanvasPolygonCommand
                {
                    Points = ReadPoints(el, warnings),
                    Filled = ReadBool(el, "filled", false),
                    Thickness = ReadFloat(el, "thickness", 1f),
                },
                "roundedRect" => new CanvasRoundedRectangleCommand
                {
                    Rect = new StoneEngine.Core.RectangleF(
                        ReadFloat(el, "x"), ReadFloat(el, "y"), ReadFloat(el, "w"), ReadFloat(el, "h")),
                    CornerRadius = ReadFloat(el, "radius", 8f),
                    Filled = ReadBool(el, "filled", false),
                    Thickness = ReadFloat(el, "thickness", 1f),
                },
                "arc" => new CanvasArcCommand
                {
                    Center = new Vector2(ReadFloat(el, "x"), ReadFloat(el, "y")),
                    Radius = new Vector2(ReadFloat(el, "rx", 48f), ReadFloat(el, "ry", 48f)),
                    StartAngle = ReadFloat(el, "start", 0f),
                    SweepAngle = ReadFloat(el, "sweep", 90f),
                    Thickness = ReadFloat(el, "thickness", 2f),
                },
                "sector" => new CanvasSectorCommand
                {
                    Center = new Vector2(ReadFloat(el, "x"), ReadFloat(el, "y")),
                    Radius = ReadFloat(el, "radius", 48f),
                    InnerRadius = ReadFloat(el, "innerRadius", 0f),
                    StartAngle = ReadFloat(el, "start", 0f),
                    SweepAngle = ReadFloat(el, "sweep", 90f),
                    Filled = ReadBool(el, "filled", true),
                    Thickness = ReadFloat(el, "thickness", 2f),
                    Segments = (int)ReadFloat(el, "segments", 0f),
                },
                "bezier" => new CanvasBezierCommand
                {
                    ControlPoints = ReadPoints(el, warnings),
                    Thickness = ReadFloat(el, "thickness", 2f),
                },
                // 九宫格是纹理图元的属性；早期把九宫格写成独立 kind "nine" 的资产也读成纹理图元
                "nine" => ReadImage(el, warnings),
                "image" => ReadImage(el, warnings),
                "text" => new CanvasTextCommand
                {
                    Text = ReadString(el, "text") ?? string.Empty,
                    Position = new Vector2(ReadFloat(el, "x"), ReadFloat(el, "y")),
                    FontAssetName = ReadString(el, "font"),
                    FontSize = ReadFloat(el, "size", 16f),
                },
                _ => null,
            };

            if (shape == null)
            {
                warnings.Add($"[Canvas] 未知图元 kind《{kind}》，已跳过");
                return null;
            }

            string? id = ReadString(el, "id");
            if (string.IsNullOrEmpty(id))
            {
                warnings.Add($"[Canvas] {kind} 图元缺少 id，已自动生成");
            }
            else
            {
                shape.Id = id;
            }

            shape.Name = ReadString(el, "name") ?? string.Empty;
            shape.Visible = ReadBool(el, "visible", true);
            shape.LayerDepth = ReadFloat(el, "layerDepth", 0f);
            shape.Color = ReadColor(el) ?? Color.White;
            shape.Locked = ReadBool(el, "locked", false);
            shape.GroupId = ReadString(el, "group");
            shape.Rotation = ReadFloat(el, "rot", 0f);   // 缺省 0 = 旧资产行为不变

            // 迁移必须在这里做：公共字段在上一步刚覆盖过 Rotation，
            // 放在 ReadImage 里会被这里的赋值清零（实测踩过）。
            if (shape is CanvasImageCommand legacyImage) MigrateTextureRotation(legacyImage);
            return shape;
        }

        #endregion

        #region 取值辅助（宽容）

        private static string? ReadString(JsonElement el, string name)
            => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static float ReadFloat(JsonElement el, string name, float fallback = 0f)
            => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;

        private static int ReadInt(JsonElement el, string name, int fallback = 0)
            => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : fallback;

        private static bool ReadBool(JsonElement el, string name, bool fallback = false)
            => el.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
                ? v.GetBoolean() : fallback;

        private static Vector2[] ReadPoints(JsonElement el, List<string> warnings)
        {
            if (!el.TryGetProperty("points", out var arr) || arr.ValueKind != JsonValueKind.Array) return Array.Empty<Vector2>();
            if (arr.GetArrayLength() % 2 != 0)
            {
                warnings.Add("[Canvas] points 数组长度为奇数，末尾零头已忽略");
            }

            int count = arr.GetArrayLength() / 2;
            var points = new Vector2[count];
            int i = 0;
            foreach (var num in arr.EnumerateArray())
            {
                if (num.ValueKind != JsonValueKind.Number) { warnings.Add("[Canvas] points 含非数值元素，已按 0 处理"); }
                float value = num.ValueKind == JsonValueKind.Number ? num.GetSingle() : 0f;
                int idx = i / 2;
                if (idx >= count) break;
                if (i % 2 == 0) points[idx].X = value;
                else points[idx].Y = value;
                i++;
            }
            return points;
        }

        private static bool TryReadVector(JsonElement el, out Vector2 value)
        {
            value = default;
            if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() < 2) return false;
            value = new Vector2(el[0].GetSingle(), el[1].GetSingle());
            return true;
        }

        /// <summary>
        /// v2 → v3 坐标系迁移：把内容从"左上角基准"平移到"中心基准"。
        /// <para>
        /// 中心取值优先级：<c>DesignSize/2</c>（用户声明过设计尺寸时最稳）→ 内容包围盒中心（未声明时兜底）。
        /// 平移后内容中心落在局部原点，与 <c>Sprite</c> 的 pivot=0.5 语义一致 ——
        /// 这是"节点原点 = 画布中心"的落地方式（运行时不需要任何额外变换）。
        /// </para>
        /// </summary>
        private static void CenterShapes(CanvasShapeAsset asset, int fromVersion, List<string> warnings)
        {
            Vector2 center;
            if (asset.DesignSize is { } design && design.X > 0f && design.Y > 0f)
            {
                center = new Vector2(design.X * 0.5f, design.Y * 0.5f);
            }
            else
            {
                var bounds = asset.GetLocalBounds();
                if (bounds.IsEmpty) return;
                center = new Vector2(bounds.X + bounds.Width * 0.5f, bounds.Y + bounds.Height * 0.5f);
            }

            if (center == Vector2.Zero) return;

            var offset = -center;
            int count = 0;
            foreach (var shape in asset.EnumerateAll())
            {
                shape.Translate(offset);
                count++;
            }
            warnings.Add($"[Canvas] 资产从 v{fromVersion} 迁移到 v{CurrentVersionForMigration()}：" +
                         $"{count} 个图元平移 ({offset.X:0.#},{offset.Y:0.#}) 以对齐中心原点");
        }

        /// <summary>迁移日志用的版本号（避免直接引用常量在方法里显得突兀）。</summary>
        private static int CurrentVersionForMigration() => CanvasShapeAsset.CurrentVersion;

        /// <summary>读源矩形（四个字段齐全才生效；否则 null = 整张纹理）。</summary>
        /// <summary>读纹理图元（含九宫格规则；旧 kind "nine" 也走这里）。</summary>
        private static CanvasImageCommand ReadImage(JsonElement el, List<string> warnings)
        {
            var image = new CanvasImageCommand
            {
                TextureName = ReadString(el, "texture"),
                Destination = new StoneEngine.Core.RectangleF(
                    ReadFloat(el, "x"), ReadFloat(el, "y"), ReadFloat(el, "w"), ReadFloat(el, "h")),
                SourceRect = ReadSourceRect(el),
                TextureRotation = ReadFloat(el, "rotation", 0f),
                Origin = new Vector2(ReadFloat(el, "ox", 0f), ReadFloat(el, "oy", 0f)),
                Effects = ReadEffects(el),
                NineSlice = new NineSliceBorder(
                    (int)ReadFloat(el, "left", 0f), (int)ReadFloat(el, "top", 0f),
                    (int)ReadFloat(el, "right", 0f), (int)ReadFloat(el, "bottom", 0f)),
                NineSliceCenter = ReadCenterMode(el),
            };

            return image;
        }

        /// <summary>
        /// 迁移旧的"纹理自身旋转（弧度，绕 Origin）"到基类"图元旋转（度，绕包围盒中心）"：
        /// 矩形中心按旧旋转搬到新位置，视觉完全一致；旧字段归零，之后只有一个旋转入口。
        /// </summary>
        private static void MigrateTextureRotation(CanvasImageCommand image)
        {
            if (image == null || MathF.Abs(image.TextureRotation) <= 1e-6f) return;

            StoneEngine.Core.RectangleF dest = image.Destination;
            var center = new Vector2(dest.X + dest.Width * 0.5f, dest.Y + dest.Height * 0.5f);
            Vector2 origin = new Vector2(dest.X + image.Origin.X, dest.Y + image.Origin.Y);
            float degrees = image.TextureRotation * 180f / MathF.PI;
            Vector2 newCenter = CanvasShapeGeometry.RotatePoint(center, origin, degrees);

            image.Destination = new StoneEngine.Core.RectangleF(
                dest.X + (newCenter.X - center.X), dest.Y + (newCenter.Y - center.Y),
                dest.Width, dest.Height);
            image.TextureRotation = 0f;
            image.Origin = Vector2.Zero;
            image.Rotation = degrees;
        }

        /// <summary>读中央填充模式（非法值回落 Stretch）。</summary>
        private static NineSliceCenterMode ReadCenterMode(JsonElement el)
        {
            string? text = ReadString(el, "center");
            if (string.IsNullOrEmpty(text)) return NineSliceCenterMode.Stretch;
            return Enum.TryParse<NineSliceCenterMode>(text, ignoreCase: true, out var mode)
                ? mode : NineSliceCenterMode.Stretch;
        }

        private static Microsoft.Xna.Framework.Rectangle? ReadSourceRect(JsonElement el)
        {
            if (!el.TryGetProperty("srcW", out _) || !el.TryGetProperty("srcH", out _)) return null;
            return new Microsoft.Xna.Framework.Rectangle(
                (int)ReadFloat(el, "srcX"), (int)ReadFloat(el, "srcY"),
                Math.Max(1, (int)ReadFloat(el, "srcW")), Math.Max(1, (int)ReadFloat(el, "srcH")));
        }

        /// <summary>读翻转标志（字符串或整数都接受）。</summary>
        private static Microsoft.Xna.Framework.Graphics.SpriteEffects ReadEffects(JsonElement el)
        {
            if (!el.TryGetProperty("effects", out var v)) return Microsoft.Xna.Framework.Graphics.SpriteEffects.None;
            if (v.ValueKind == JsonValueKind.String)
            {
                return v.GetString() switch
                {
                    "flipH" => Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally,
                    "flipV" => Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipVertically,
                    "flipBoth" => Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally
                                  | Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipVertically,
                    _ => Microsoft.Xna.Framework.Graphics.SpriteEffects.None,
                };
            }
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int raw))
                return (Microsoft.Xna.Framework.Graphics.SpriteEffects)raw;
            return Microsoft.Xna.Framework.Graphics.SpriteEffects.None;
        }

        private static Color? ReadColor(JsonElement el, string propertyName = "color")
        {
            if (!el.TryGetProperty(propertyName, out var c)) return null;
            if (c.ValueKind == JsonValueKind.Array)
            {
                int len = c.GetArrayLength();
                if (len < 3) return null;
                byte r = (byte)Math.Clamp(c[0].GetInt32(), 0, 255);
                byte g = (byte)Math.Clamp(c[1].GetInt32(), 0, 255);
                byte b = (byte)Math.Clamp(c[2].GetInt32(), 0, 255);
                byte a = len >= 4 ? (byte)Math.Clamp(c[3].GetInt32(), 0, 255) : (byte)255;
                return new Color(r, g, b, a);
            }
            if (c.ValueKind == JsonValueKind.String)
            {
                string? s = c.GetString();
                if (string.IsNullOrEmpty(s)) return null;
                if (s.StartsWith('#')) s = s[1..];
                if (s.Length is 6 or 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint packed))
                {
                    byte r = (byte)((packed >> 24) & 0xFF);
                    byte g = (byte)((packed >> 16) & 0xFF);
                    byte b = (byte)((packed >> 8) & 0xFF);
                    byte a = s.Length == 8 ? (byte)(packed & 0xFF) : (byte)255;
                    return new Color(r, g, b, a);
                }
            }
            return null;
        }

        #endregion
    }
}
