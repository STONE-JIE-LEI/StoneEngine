using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 工程级后处理配置 ↔ 运行时效果集合的桥。
    /// <para>
    /// 编辑器面板与 F5 Player 都调用同一入口：
    /// <list type="number">
    /// <item>内置效果按 <see cref="PostProcessingEffectKinds"/> 设置 Enabled/Order/参数；</item>
    /// <item>自定义效果按 .ppef 资产名重新解析并创建 <see cref="PpefEffect"/>，再加入同一个集合；</item>
    /// <item>两条路径最终都进入 <see cref="PostProcessingRenderer"/> 的 Order → Source/Destination 链。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class PostProcessingSettingsApplier
    {
        /// <summary>
        /// 应用一份后处理配置。会先移除/释放现有自定义效果，再按配置重建；
        /// 内置效果为静态单例，只改参数与开关，不重建。
        /// </summary>
        /// <param name="effects">目标集合（通常为 <see cref="PostProcessingRenderer.Effects"/>）。</param>
        /// <param name="settings">工程配置；null = 不改动。</param>
        /// <param name="contentRoot">Content 根目录（解析 .ppef）；可为 null（仅应用内置效果）。</param>
        /// <returns>告警列表（空 = 全部成功）。</returns>
        public static IReadOnlyList<string> Apply(PostProcessingEffectCollection effects,
            PostProcessingSettings? settings, string? contentRoot)
        {
            var warnings = new List<string>();
            if (effects == null || settings == null) return warnings;
            settings.Effects ??= new List<PostProcessingEffectEntry>();

            effects.DisposeCustom();

            // 旧工程/空配置：把静态内置效果复位到引擎默认，避免沿用上一个工程的参数。
            bool hasBloom = settings.Effects.Any(e => e?.Kind == PostProcessingEffectKinds.Bloom);
            bool hasGrade = settings.Effects.Any(e => e?.Kind == PostProcessingEffectKinds.ColorGrading);
            if (!hasBloom)
            {
                PostProcessingEffectCollection.Bloom.Reset();
                PostProcessingEffectCollection.Bloom.Order = BloomEffect.DefaultOrder;
                PostProcessingEffectCollection.Bloom.Enabled = true;
            }
            if (!hasGrade)
            {
                // 与 ColorGradingEffect 构造函数默认值一致（Reset() 是"中性"，会改掉出厂 1.05/0.3）。
                var grade = PostProcessingEffectCollection.ColorGrading;
                grade.Exposure = 1.0f;
                grade.Contrast = 1.05f;
                grade.Saturation = 1.0f;
                grade.TintColor = Microsoft.Xna.Framework.Color.White;
                grade.Vignette = 0.3f;
                grade.Order = ColorGradingEffect.DefaultOrder;
                grade.Enabled = true;
            }

            foreach (var entry in settings.Effects)
            {
                if (entry == null) continue;
                switch (entry.Kind)
                {
                    case PostProcessingEffectKinds.Bloom:
                        ApplyBloom(entry, warnings);
                        break;
                    case PostProcessingEffectKinds.ColorGrading:
                        ApplyColorGrading(entry, warnings);
                        break;
                    case PostProcessingEffectKinds.Ppef:
                        ApplyPpef(effects, entry, contentRoot, warnings);
                        break;
                    default:
                        warnings.Add($"[PostProcess] 未知效果种类「{entry.Kind}」，已跳过。");
                        break;
                }
            }
            return warnings;
        }

        /// <summary>从运行时集合生成可落盘的工程配置（编辑器面板保存用）。</summary>
        public static PostProcessingSettings Capture(PostProcessingEffectCollection effects)
        {
            var settings = new PostProcessingSettings();
            if (effects == null) return settings;

            var bloom = PostProcessingEffectCollection.Bloom;
            settings.Effects.Add(new PostProcessingEffectEntry
            {
                Kind = PostProcessingEffectKinds.Bloom,
                Enabled = bloom.Enabled,
                Order = bloom.Order,
                Parameters = new Dictionary<string, JsonElement?>(StringComparer.Ordinal)
                {
                    ["quality"] = ToJson((int)bloom.Quality),
                    ["threshold"] = ToJson(bloom.Threshold),
                    ["intensity"] = ToJson(bloom.Intensity),
                    ["radius"] = ToJson(bloom.Radius),
                },
            });

            var grade = PostProcessingEffectCollection.ColorGrading;
            settings.Effects.Add(new PostProcessingEffectEntry
            {
                Kind = PostProcessingEffectKinds.ColorGrading,
                Enabled = grade.Enabled,
                Order = grade.Order,
                Parameters = new Dictionary<string, JsonElement?>(StringComparer.Ordinal)
                {
                    ["exposure"] = ToJson(grade.Exposure),
                    ["contrast"] = ToJson(grade.Contrast),
                    ["saturation"] = ToJson(grade.Saturation),
                    ["vignette"] = ToJson(grade.Vignette),
                    ["tintColor"] = ToJson(new[]
                    {
                        grade.TintColor.R / 255f, grade.TintColor.G / 255f,
                        grade.TintColor.B / 255f, grade.TintColor.A / 255f,
                    }),
                },
            });

            foreach (var effect in effects.Ordered)
            {
                if (effect is not PpefEffect ppef) continue;
                settings.Effects.Add(new PostProcessingEffectEntry
                {
                    Kind = PostProcessingEffectKinds.Ppef,
                    Asset = ppef.AssetName,
                    Enabled = ppef.Enabled,
                    Order = ppef.Order,
                    Parameters = ppef.CaptureParameters(),
                });
            }
            return settings;
        }

        private static void ApplyBloom(PostProcessingEffectEntry entry, List<string> warnings)
        {
            var bloom = PostProcessingEffectCollection.Bloom;
            bloom.Enabled = entry.Enabled;
            bloom.Order = entry.Order;
            if (TryFloat(entry, "threshold", out float threshold)) bloom.Threshold = threshold;
            if (TryFloat(entry, "intensity", out float intensity)) bloom.Intensity = intensity;
            if (TryFloat(entry, "radius", out float radius)) bloom.Radius = radius;
            if (entry.Parameters.TryGetValue("quality", out var qualityEl) && qualityEl is JsonElement qe)
            {
                if (qe.ValueKind == JsonValueKind.Number && qe.TryGetInt32(out int qi)
                    && Enum.IsDefined(typeof(PostProcessingQuality), qi))
                {
                    bloom.Quality = (PostProcessingQuality)qi;
                }
                else if (qe.ValueKind == JsonValueKind.String
                         && Enum.TryParse(qe.GetString(), true, out PostProcessingQuality q))
                {
                    bloom.Quality = q;
                }
                else
                {
                    warnings.Add("[PostProcess] Bloom.quality 值非法，保持原值。");
                }
            }
        }

        private static void ApplyColorGrading(PostProcessingEffectEntry entry, List<string> warnings)
        {
            var grade = PostProcessingEffectCollection.ColorGrading;
            grade.Enabled = entry.Enabled;
            grade.Order = entry.Order;
            if (TryFloat(entry, "exposure", out float exposure)) grade.Exposure = exposure;
            if (TryFloat(entry, "contrast", out float contrast)) grade.Contrast = contrast;
            if (TryFloat(entry, "saturation", out float saturation)) grade.Saturation = saturation;
            if (TryFloat(entry, "vignette", out float vignette)) grade.Vignette = vignette;
            if (entry.Parameters.TryGetValue("tintColor", out var tintEl) && tintEl is JsonElement te
                && PpefValueCodec.TryRead(PpefParameterType.Color, te, out object? tint, out _)
                && tint is Microsoft.Xna.Framework.Color color)
            {
                grade.TintColor = color;
            }
        }

        private static void ApplyPpef(PostProcessingEffectCollection effects, PostProcessingEffectEntry entry,
            string? contentRoot, List<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(entry.Asset))
            {
                warnings.Add("[PostProcess] .ppef 条目缺少 asset。");
                return;
            }
            if (string.IsNullOrWhiteSpace(contentRoot))
            {
                warnings.Add($"[PostProcess] 没有 Content 根目录，无法加载《{entry.Asset}》。");
                return;
            }

            string relative = entry.Asset.Replace('/', Path.DirectorySeparatorChar);
            if (!relative.EndsWith(".ppef", StringComparison.OrdinalIgnoreCase))
                relative += ".ppef";
            string path = Path.Combine(contentRoot, relative);
            var local = new List<string>();
            var asset = PpefAsset.LoadFromFile(path, Path.GetFileNameWithoutExtension(relative), local);
            warnings.AddRange(local);
            if (asset == null) return;

            var effect = new PpefEffect(asset, entry.Asset)
            {
                Enabled = entry.Enabled,
                Order = entry.Order,
            };
            foreach (var (name, json) in entry.Parameters)
                effect.SetParameterJson(name, json);
            effects.Add(effect);
        }

        private static bool TryFloat(PostProcessingEffectEntry entry, string name, out float value)
        {
            value = 0f;
            if (!entry.Parameters.TryGetValue(name, out var el) || el is not JsonElement e) return false;
            if (e.ValueKind != JsonValueKind.Number) return false;
            value = e.GetSingle();
            return true;
        }

        private static JsonElement ToJson(object value)
        {
            string json = JsonSerializer.Serialize(value);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
    }
}
