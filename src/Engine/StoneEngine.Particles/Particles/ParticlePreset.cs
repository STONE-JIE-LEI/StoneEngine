using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using StoneEngine.SceneAssets;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 粒子预设文件（<c>.sepps</c>，Particle Preset）的内存模型。
    /// <para>
    /// 一个预设可包含<b>一个或多个发射器</b>：单发射器预设用于复用火焰/烟雾等效果；
    /// 「导出全部发射器」可把整套多发射器效果存成一个文件。
    /// 所有字段都来自 <see cref="ParticleEmitterData"/>（含曲线/渐变/图集区域/纹理引用），
    /// 不包含运行时粒子池或节点变换。
    /// </para>
    /// </summary>
    public sealed class ParticlePreset
    {
        /// <summary>格式版本（当前 <see cref="ParticlePresetSerializer.CurrentVersion"/>）。</summary>
        public int Version { get; set; } = ParticlePresetSerializer.CurrentVersion;

        /// <summary>预设显示名（默认取文件名）。</summary>
        public string Name { get; set; } = "ParticlePreset";

        /// <summary>发射器配置列表（深拷贝；面板导入时写入 <c>ParticleSystem.EmitterData</c>）。</summary>
        public List<ParticleEmitterData> Emitters { get; set; } = new();

        /// <summary>深拷贝。</summary>
        /// <returns>副本。</returns>
        public ParticlePreset Clone()
        {
            var copy = new ParticlePreset { Version = Version, Name = Name };
            foreach (ParticleEmitterData emitter in Emitters)
                copy.Emitters.Add(emitter.Clone());
            return copy;
        }
    }

    /// <summary>
    /// <c>.sepps</c>（Particle Preset）序列化：引擎元数据 JSON，结构：
    /// <code>
    /// { "version": 1, "name": "Fire",
    ///   "emitters": [ { "MaxParticles": 300, ..., "Lifecycle": {...} } ] }
    /// </code>
    /// <para>
    /// 发射器字段复用场景资产的同一套转换器（Color/Vector2/Rectangle + 曲线/渐变），
    /// 因此宿主必须已调用 <see cref="ParticlesSceneSerialization.RegisterSceneConverters"/>
    /// （编辑器/Player/ConsoleVerify 启动时都会调用）。
    /// </para>
    /// <para>版本高于当前版本时返回 null + 警告，避免旧编辑器静默丢字段。</para>
    /// </summary>
    public static class ParticlePresetSerializer
    {
        /// <summary>当前 <c>.sepps</c> 格式版本。</summary>
        public const int CurrentVersion = 1;

        /// <summary>文件扩展名（含点）。</summary>
        public const string Extension = ".sepps";

        /// <summary>序列化为 JSON 文本。</summary>
        /// <param name="preset">预设。</param>
        /// <returns>JSON 文本。</returns>
        public static string Serialize(ParticlePreset preset)
        {
            if (preset == null) throw new ArgumentNullException(nameof(preset));

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", CurrentVersion);
                writer.WriteString("name", preset.Name ?? string.Empty);
                writer.WritePropertyName("emitters");
                JsonElement? emitters = SceneAssetSerializer.ValueToJson(
                    preset.Emitters ?? new List<ParticleEmitterData>(),
                    typeof(List<ParticleEmitterData>));
                if (emitters is JsonElement element)
                    element.WriteTo(writer);
                else
                {
                    writer.WriteStartArray();
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>从 JSON 文本解析；失败/版本过高返回 null 并写入 <paramref name="warnings"/>。</summary>
        /// <param name="json">JSON 文本。</param>
        /// <param name="warnings">警告收集（可空）。</param>
        /// <returns>预设；失败为 null。</returns>
        public static ParticlePreset? Deserialize(string json, List<string>? warnings = null)
        {
            warnings ??= new List<string>();
            if (string.IsNullOrWhiteSpace(json))
            {
                warnings.Add("[SEPPS] 内容为空。");
                return null;
            }
            try
            {
                using var doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    warnings.Add("[SEPPS] 根节点应为对象。");
                    return null;
                }

                int version = 1;
                if (root.TryGetProperty("version", out JsonElement versionEl)
                    && versionEl.ValueKind == JsonValueKind.Number)
                {
                    version = versionEl.GetInt32();
                }
                if (version > CurrentVersion)
                {
                    warnings.Add($"[SEPPS] 格式版本 v{version} 高于当前支持 v{CurrentVersion}，请升级引擎。");
                    return null;
                }

                string name = "ParticlePreset";
                if (root.TryGetProperty("name", out JsonElement nameEl)
                    && nameEl.ValueKind == JsonValueKind.String)
                {
                    name = nameEl.GetString() ?? name;
                }

                if (!root.TryGetProperty("emitters", out JsonElement emittersEl)
                    || emittersEl.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add("[SEPPS] 缺少 emitters 数组。");
                    return null;
                }

                var emitters = SceneAssetSerializer.ValueToClr(
                    emittersEl, typeof(List<ParticleEmitterData>)) as List<ParticleEmitterData>;
                if (emitters == null)
                {
                    warnings.Add("[SEPPS] emitters 解析失败。");
                    return null;
                }

                var preset = new ParticlePreset { Version = version, Name = name };
                foreach (ParticleEmitterData? emitter in emitters)
                {
                    if (emitter == null) continue;
                    emitter.Normalize();
                    preset.Emitters.Add(emitter);
                }
                if (preset.Emitters.Count == 0)
                {
                    warnings.Add("[SEPPS] 没有有效发射器。");
                    return null;
                }
                return preset;
            }
            catch (Exception ex)
            {
                warnings.Add($"[SEPPS] 解析失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>保存到文件（目录不存在时自动创建；UTF-8 无 BOM）。</summary>
        /// <param name="preset">预设。</param>
        /// <param name="path">目标路径。</param>
        public static void SaveToFile(ParticlePreset preset, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("路径为空", nameof(path));
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, Serialize(preset), new UTF8Encoding(false));
        }

        /// <summary>从文件读取；失败返回 null 并写入 <paramref name="warnings"/>。</summary>
        /// <param name="path">文件路径。</param>
        /// <param name="warnings">警告收集（可空）。</param>
        /// <returns>预设；失败为 null。</returns>
        public static ParticlePreset? LoadFromFile(string path, List<string>? warnings = null)
        {
            warnings ??= new List<string>();
            try
            {
                if (!File.Exists(path))
                {
                    warnings.Add($"[SEPPS] 文件不存在：{path}");
                    return null;
                }
                ParticlePreset? preset = Deserialize(File.ReadAllText(path), warnings);
                if (preset != null && string.IsNullOrWhiteSpace(preset.Name))
                    preset.Name = Path.GetFileNameWithoutExtension(path);
                return preset;
            }
            catch (Exception ex)
            {
                warnings.Add($"[SEPPS] 读取失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
    }
}
