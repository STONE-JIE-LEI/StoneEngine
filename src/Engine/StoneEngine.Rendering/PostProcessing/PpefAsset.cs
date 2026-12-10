using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// .ppef 参数值类型。编辑器按类型选择控件，运行时按类型调用
    /// <c>EffectParameter.SetValue</c>；与 .anim / .sepa 一样，文件只是数据，不包含 C# 代码。
    /// </summary>
    public enum PpefParameterType
    {
        /// <summary>float（单分量）。</summary>
        Float,
        /// <summary>int（单分量）。</summary>
        Int,
        /// <summary>bool。</summary>
        Bool,
        /// <summary>Vector2。</summary>
        Vector2,
        /// <summary>Vector3。</summary>
        Vector3,
        /// <summary>Vector4。</summary>
        Vector4,
        /// <summary>Color（RGBA，0..1 数组或 #RRGGBB[AA]）。</summary>
        Color,
        /// <summary>纹理参数（值 = Content 下的纹理资产名）。</summary>
        Texture,
    }

    /// <summary>一条 .ppef 参数声明（名称 / 类型 / 默认值 / 纹理资产）。</summary>
    public sealed class PpefParameter
    {
        /// <summary>Shader 里的参数名（区分大小写）。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>值类型。</summary>
        public PpefParameterType Type { get; init; } = PpefParameterType.Float;

        /// <summary>默认值（CLR：float/int/bool/Vector2/Vector3/Vector4/Color/string）。</summary>
        public object? DefaultValue { get; init; }

        /// <summary>解析 .ppef 时的告警（编辑器原样展示）。</summary>
        public string? Warning { get; init; }
    }

    /// <summary>
    /// .ppef（Post-Processing Effect File）解析结果。
    /// <para>
    /// 文件格式（UTF-8 JSON，允许 // 注释与尾逗号）：
    /// <code>
    /// {
    ///   "schema": 1,
    ///   "name": "Vignette",
    ///   "shader": "Shaders/post_vignette",
    ///   "technique": "PostProcess",
    ///   "inputTexture": "SceneTex",
    ///   "order": 150,
    ///   "enabled": true,
    ///   "parameters": [
    ///     { "name": "Intensity", "type": "float", "value": 0.8 },
    ///     { "name": "Center", "type": "vector2", "value": [0.5, 0.5] },
    ///     { "name": "Tint", "type": "color", "value": [1, 0.8, 0.6, 1] },
    ///     { "name": "Mask", "type": "texture", "value": "Textures/mask" }
    ///   ]
    /// }
    /// </code>
    /// </para>
    /// <para>
    /// <b>约定</b>：shader 只写像素着色器，全屏 Pass 由引擎的 SpriteBatch 提供顶点着色器；
    /// <see cref="InputTexture"/> 默认 <c>SceneTex</c>，效果直接从该参数读取上游 RT。
    /// </para>
    /// </summary>
    public sealed class PpefAsset
    {
        /// <summary>当前支持的 schema 版本。</summary>
        public const int CurrentSchemaVersion = 1;

        /// <summary>效果显示名（缺省 = 文件名）。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>着色器资源名（Content 下 .fx/.mgfxo 的相对路径，去扩展名）。</summary>
        public string Shader { get; init; } = string.Empty;

        /// <summary>Technique 名；空 = 取第一个。</summary>
        public string Technique { get; init; } = string.Empty;

        /// <summary>输入纹理的 shader 参数名，默认 SceneTex。</summary>
        public string InputTexture { get; init; } = "SceneTex";

        /// <summary>链内顺序。</summary>
        public int Order { get; init; } = 150;

        /// <summary>默认是否启用。</summary>
        public bool Enabled { get; init; } = true;

        /// <summary>参数声明（按文件顺序）。</summary>
        public IReadOnlyList<PpefParameter> Parameters { get; init; } = Array.Empty<PpefParameter>();

        /// <summary>解析告警（编辑器展示；空表示干净）。</summary>
        public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

        /// <summary>从文件加载 .ppef；不存在/非法 JSON 返回 null，并写入 warnings。</summary>
        public static PpefAsset? LoadFromFile(string path, string? fallbackName, List<string>? warnings = null)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                warnings?.Add($"[PPEF] 文件不存在：{path}");
                return null;
            }
            try
            {
                return LoadFromJson(File.ReadAllText(path), fallbackName, warnings);
            }
            catch (Exception ex)
            {
                warnings?.Add($"[PPEF] 读取失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>从 JSON 文本解析 .ppef。</summary>
        public static PpefAsset? LoadFromJson(string json, string? fallbackName, List<string>? warnings = null)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var localWarnings = new List<string>();
            try
            {
                using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                });
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    warnings?.Add("[PPEF] 根节点必须是对象。");
                    return null;
                }

                string name = GetString(root, "name") ?? fallbackName ?? "PostProcess";
                string shader = GetString(root, "shader") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(shader))
                    localWarnings.Add("[PPEF] 缺少 shader（Content 下资源名，去扩展名）。");

                string technique = GetString(root, "technique") ?? string.Empty;
                string inputTexture = GetString(root, "inputTexture") ?? "SceneTex";
                int order = GetInt(root, "order") ?? 150;
                bool enabled = GetBool(root, "enabled") ?? true;

                var parameters = new List<PpefParameter>();
                if (root.TryGetProperty("parameters", out var paramsEl)
                    && paramsEl.ValueKind == JsonValueKind.Array)
                {
                    int index = 0;
                    foreach (var p in paramsEl.EnumerateArray())
                    {
                        if (p.ValueKind != JsonValueKind.Object)
                        {
                            localWarnings.Add($"[PPEF] parameters[{index}] 不是对象，已跳过。");
                            index++;
                            continue;
                        }

                        string pname = GetString(p, "name") ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(pname))
                        {
                            localWarnings.Add($"[PPEF] parameters[{index}] 缺少 name，已跳过。");
                            index++;
                            continue;
                        }

                        var type = ParseType(GetString(p, "type"), localWarnings, pname);
                        string? warning = null;
                        object? value = null;
                        if (p.TryGetProperty("value", out var valueEl))
                        {
                            if (!PpefValueCodec.TryRead(type, valueEl, out value, out string why))
                            {
                                warning = $"[PPEF] 参数 {pname} 默认值解析失败：{why}";
                                localWarnings.Add(warning);
                                value = PpefValueCodec.DefaultFor(type);
                            }
                        }
                        else
                        {
                            value = PpefValueCodec.DefaultFor(type);
                        }

                        parameters.Add(new PpefParameter
                        {
                            Name = pname,
                            Type = type,
                            DefaultValue = value,
                            Warning = warning,
                        });
                        index++;
                    }
                }

                warnings?.AddRange(localWarnings);
                return new PpefAsset
                {
                    Name = name,
                    Shader = shader,
                    Technique = technique,
                    InputTexture = inputTexture,
                    Order = order,
                    Enabled = enabled,
                    Parameters = parameters,
                    Warnings = localWarnings,
                };
            }
            catch (Exception ex)
            {
                warnings?.Add($"[PPEF] JSON 解析失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private static PpefParameterType ParseType(string? text, List<string> warnings, string parameter)
        {
            string t = (text ?? "float").Trim().ToLowerInvariant();
            switch (t)
            {
                case "float": return PpefParameterType.Float;
                case "int":
                case "integer": return PpefParameterType.Int;
                case "bool":
                case "boolean": return PpefParameterType.Bool;
                case "vector2":
                case "vec2": return PpefParameterType.Vector2;
                case "vector3":
                case "vec3": return PpefParameterType.Vector3;
                case "vector4":
                case "vec4": return PpefParameterType.Vector4;
                case "color":
                case "colour": return PpefParameterType.Color;
                case "texture":
                case "tex": return PpefParameterType.Texture;
                default:
                    warnings.Add($"[PPEF] 参数 {parameter} 的类型「{text}」未知，按 float 处理。");
                    return PpefParameterType.Float;
            }
        }

        private static string? GetString(JsonElement obj, string name)
            => obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
                ? el.GetString() : null;

        private static int? GetInt(JsonElement obj, string name)
            => obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number
               && el.TryGetInt32(out int value) ? value : null;

        private static bool? GetBool(JsonElement obj, string name)
            => obj.TryGetProperty(name, out var el)
                ? el.ValueKind == JsonValueKind.True ? true
                : el.ValueKind == JsonValueKind.False ? false : null
                : null;
    }

    /// <summary>.ppef 参数值 ↔ JSON / CLR 转换（解析、编辑器、配置保存共用）。</summary>
    public static class PpefValueCodec
    {
        /// <summary>按类型给安全默认值。</summary>
        public static object DefaultFor(PpefParameterType type) => type switch
        {
            PpefParameterType.Float => 0f,
            PpefParameterType.Int => 0,
            PpefParameterType.Bool => false,
            PpefParameterType.Vector2 => new Vector2(0f, 0f),
            PpefParameterType.Vector3 => new Vector3(0f, 0f, 0f),
            PpefParameterType.Vector4 => new Vector4(0f, 0f, 0f, 0f),
            PpefParameterType.Color => Color.White,
            PpefParameterType.Texture => string.Empty,
            _ => 0f,
        };

        /// <summary>JSON → CLR。</summary>
        public static bool TryRead(PpefParameterType type, JsonElement el, out object? value, out string error)
        {
            value = null;
            error = string.Empty;
            try
            {
                switch (type)
                {
                    case PpefParameterType.Float:
                        if (el.ValueKind != JsonValueKind.Number) { error = "期望数字"; return false; }
                        value = el.GetSingle();
                        return true;
                    case PpefParameterType.Int:
                        if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out int i)) { error = "期望整数"; return false; }
                        value = i;
                        return true;
                    case PpefParameterType.Bool:
                        if (el.ValueKind == JsonValueKind.True) { value = true; return true; }
                        if (el.ValueKind == JsonValueKind.False) { value = false; return true; }
                        error = "期望 true/false";
                        return false;
                    case PpefParameterType.Vector2:
                    {
                        if (!TryReadFloats(el, 2, out var a)) { error = "期望 [x,y]"; return false; }
                        value = new Vector2(a[0], a[1]); return true;
                    }
                    case PpefParameterType.Vector3:
                    {
                        if (!TryReadFloats(el, 3, out var a)) { error = "期望 [x,y,z]"; return false; }
                        value = new Vector3(a[0], a[1], a[2]); return true;
                    }
                    case PpefParameterType.Vector4:
                    {
                        if (!TryReadFloats(el, 4, out var a)) { error = "期望 [x,y,z,w]"; return false; }
                        value = new Vector4(a[0], a[1], a[2], a[3]); return true;
                    }
                    case PpefParameterType.Color:
                    {
                        if (el.ValueKind == JsonValueKind.String)
                        {
                            if (!TryParseHexColor(el.GetString(), out var c)) { error = "期望 #RRGGBB[AA]"; return false; }
                            value = c; return true;
                        }
                        if (!TryReadFloats(el, 4, out var a)) { error = "期望 [r,g,b,a] 或 #RRGGBBAA"; return false; }
                        value = new Color(
                            Math.Clamp(a[0], 0f, 1f), Math.Clamp(a[1], 0f, 1f),
                            Math.Clamp(a[2], 0f, 1f), Math.Clamp(a[3], 0f, 1f));
                        return true;
                    }
                    case PpefParameterType.Texture:
                        if (el.ValueKind != JsonValueKind.String) { error = "期望纹理资产名"; return false; }
                        value = el.GetString() ?? string.Empty;
                        return true;
                    default:
                        error = "未知类型";
                        return false;
                }
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>CLR → JSON（保存工程/game.json 用；避免直接返回 JsonElement 的池化缓冲）。</summary>
        public static JsonElement? ToJson(PpefParameterType type, object? value)
        {
            object? payload = type switch
            {
                PpefParameterType.Float => value is float f ? f : 0f,
                PpefParameterType.Int => value is int i ? i : 0,
                PpefParameterType.Bool => value is bool b && b,
                PpefParameterType.Vector2 => value is Vector2 v2 ? new[] { v2.X, v2.Y } : new[] { 0f, 0f },
                PpefParameterType.Vector3 => value is Vector3 v3 ? new[] { v3.X, v3.Y, v3.Z } : new[] { 0f, 0f, 0f },
                PpefParameterType.Vector4 => value is Vector4 v4 ? new[] { v4.X, v4.Y, v4.Z, v4.W } : new[] { 0f, 0f, 0f, 0f },
                PpefParameterType.Color => value is Color c ? new[] { c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f } : new[] { 1f, 1f, 1f, 1f },
                PpefParameterType.Texture => value as string ?? string.Empty,
                _ => value,
            };
            string json = JsonSerializer.Serialize(payload);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        private static bool TryReadFloats(JsonElement el, int count, out float[] values)
        {
            values = Array.Empty<float>();
            if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() < count) return false;
            var a = new float[count];
            int i = 0;
            foreach (var item in el.EnumerateArray())
            {
                if (i >= count) break;
                if (item.ValueKind != JsonValueKind.Number) return false;
                a[i++] = item.GetSingle();
            }
            values = a;
            return true;
        }

        private static bool TryParseHexColor(string? text, out Color color)
        {
            color = Color.White;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string h = text.Trim().TrimStart('#');
            if (h.Length != 6 && h.Length != 8) return false;
            try
            {
                byte r = Convert.ToByte(h.Substring(0, 2), 16);
                byte g = Convert.ToByte(h.Substring(2, 2), 16);
                byte b = Convert.ToByte(h.Substring(4, 2), 16);
                byte a = h.Length == 8 ? Convert.ToByte(h.Substring(6, 2), 16) : (byte)255;
                color = new Color(r, g, b, a);
                return true;
            }
            catch { return false; }
        }
    }
}
