using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using StoneEngine.SceneAssets;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 粒子模块进入<b>场景资产</b>的序列化入口。
    /// <para>
    /// 背景：<c>ParticleGradientKey</c> / <c>ParticleCurveKey</c> 是「只有公共字段」的结构体，
    /// 而 <c>SceneAssetSerializer.JsonOptions</c> 未启用 <c>IncludeFields</c> ——
    /// 直接交给 System.Text.Json 会<b>静默序列化成空对象</b>（改完保存再打开就没了）。
    /// 故按拍板方案为其提供专用转换器（紧凑数组格式，可手编可 diff）。
    /// </para>
    /// <para>使用方式：宿主在启动时调用一次 <see cref="RegisterSceneConverters"/>（幂等）。</para>
    /// </summary>
    public static class ParticlesSceneSerialization
    {
        /// <summary>把粒子模块的渐变/曲线转换器注册进场景资产序列化选项（幂等）。</summary>
        public static void RegisterSceneConverters()
        {
            SceneAssetSerializer.AddConverter(new ParticleGradientJsonConverter());
            SceneAssetSerializer.AddConverter(new ParticleCurveJsonConverter());
        }
    }

    /// <summary>JSON：{"time":0.25,"color":"#ff8800ff"}</summary>
    public sealed class ParticleGradientJsonConverter : JsonConverter<ParticleGradient>
    {
        public override ParticleGradient Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var gradient = new ParticleGradient();
            if (reader.TokenType != JsonTokenType.StartArray) return gradient;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                float time = 0f; string? color = null;
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        string prop = reader.GetString() ?? string.Empty;
                        if (!reader.Read()) break;
                        if (prop == "time") time = reader.GetSingle();
                        else if (prop == "color") color = reader.GetString();
                    }
                }
                if (color != null)
                    gradient.AddKey(time, StoneEngine.SceneAssets.SceneAssetSerializer.ColorFromHex(color));
            }
            return gradient;
        }

        public override void Write(Utf8JsonWriter writer, ParticleGradient value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var key in value.Keys)
            {
                writer.WriteStartObject();
                writer.WriteNumber("time", key.Time);
                writer.WriteString("color", StoneEngine.SceneAssets.SceneAssetSerializer.ColorToHex(key.Color));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
    }

    /// <summary>JSON：{"interpolation":"Linear","keys":[{"time":0.0,"value":1.0}, ...]}</summary>
    public sealed class ParticleCurveJsonConverter : JsonConverter<ParticleCurve>
    {
        public override ParticleCurve Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var curve = new ParticleCurve();
            if (reader.TokenType != JsonTokenType.StartObject) return curve;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;
                if (prop == "interpolation" && reader.TokenType == JsonTokenType.String)
                {
                    if (Enum.TryParse<ParticleCurveInterpolation>(reader.GetString(), out var mode))
                        curve.Interpolation = mode;
                }
                else if (prop == "keys" && reader.TokenType == JsonTokenType.StartArray)
                {
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        float time = 0f, val = 0f;
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                            {
                                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                                string p2 = reader.GetString() ?? string.Empty;
                                if (!reader.Read()) break;
                                if (p2 == "time") time = reader.GetSingle();
                                else if (p2 == "value") val = reader.GetSingle();
                            }
                        }
                        curve.AddKey(time, val);
                    }
                }
            }
            return curve;
        }

        public override void Write(Utf8JsonWriter writer, ParticleCurve value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString("interpolation", value.Interpolation.ToString());
            writer.WritePropertyName("keys");
            writer.WriteStartArray();
            foreach (var key in value.Keys)
            {
                writer.WriteStartObject();
                writer.WriteNumber("time", key.Time);
                writer.WriteNumber("value", key.Value);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
    }
}
