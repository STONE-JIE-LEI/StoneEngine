using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StoneEngine.Core;
using StoneEngine.SceneAssets;

namespace StoneEngine.Runtime
{
    /// <summary>一个可配置的 EngineGame 组件及其可编辑属性。</summary>
    public sealed record EngineSettingsTarget(
        string Key,
        object Target,
        IReadOnlyList<ScenePropertyInfo> Properties);

    /// <summary>
    /// 引擎级组件配置的捕获、应用与草稿读写。
    /// <para>
    /// 只处理 <see cref="EngineGame.Components"/> 中带 <c>[SceneProperty]</c> 的组件；
    /// 键按类型全名生成，同类型多实例追加 <c>#n</c>。
    /// </para>
    /// </summary>
    public static class EngineSettingsApplier
    {
        /// <summary>枚举当前游戏里可配置的组件（含只读属性，供检查器展示）。</summary>
        public static IReadOnlyList<EngineSettingsTarget> Describe(EngineGame game)
        {
            var targets = new List<EngineSettingsTarget>();
            if (game == null) return targets;
            foreach (var (key, target) in EnumerateTargets(game.Components))
            {
                var properties = ScenePropertyReflection.GetProperties(target.GetType());
                if (properties.Count == 0) continue;
                targets.Add(new EngineSettingsTarget(key, target, properties));
            }
            return targets;
        }

        /// <summary>捕获完整配置快照；只写入可写属性（只读状态不落盘）。</summary>
        public static EngineSettings Capture(EngineGame game)
        {
            if (game == null) return new EngineSettings();
            return Capture(game.Components.Cast<object>());
        }

        /// <summary>捕获一组对象的完整配置快照（测试/编辑器默认值用）。</summary>
        public static EngineSettings Capture(IEnumerable<object> targets)
        {
            var settings = new EngineSettings();
            foreach (var (key, target) in EnumerateTargets(targets))
            {
                var properties = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
                foreach (var info in ScenePropertyReflection.GetProperties(target.GetType()))
                {
                    if (!info.CanReadEffective || !info.CanWriteEffective) continue;
                    object? value = ScenePropertyReflection.GetValue(target, info);
                    JsonElement? json = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
                    if (json != null) properties[info.Name] = json;
                }
                if (properties.Count > 0) settings.Components[key] = properties;
            }
            return settings;
        }

        /// <summary>把配置应用到当前游戏组件；返回逐项失败警告。</summary>
        public static List<string> Apply(EngineGame game, EngineSettings? settings)
        {
            if (game == null) return new List<string>();
            return Apply(game.Components.Cast<object>(), settings);
        }

        /// <summary>把配置应用到一组对象；返回逐项失败警告。</summary>
        public static List<string> Apply(IEnumerable<object> targets, EngineSettings? settings)
        {
            var warnings = new List<string>();
            if (settings?.Components == null || settings.Components.Count == 0) return warnings;

            foreach (var (key, target) in EnumerateTargets(targets))
            {
                if (!settings.Components.TryGetValue(key, out var values) || values == null) continue;
                foreach (var info in ScenePropertyReflection.GetProperties(target.GetType()))
                {
                    if (!info.CanWriteEffective) continue;
                    if (!values.TryGetValue(info.Name, out var json)) continue;
                    object? value;
                    try
                    {
                        value = SceneAssetSerializer.ValueToClr(json, info.PropertyType);
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"[EngineSettings] {key}.{info.Name} 值解析失败：{ex.Message}");
                        continue;
                    }
                    if (!ScenePropertyReflection.SetValue(target, info, value))
                        warnings.Add($"[EngineSettings] {key}.{info.Name} 写入失败。");
                }
            }
            return warnings;
        }

        /// <summary>把单个属性写入配置草稿。返回是否成功。</summary>
        public static bool Set(EngineSettings settings, string key, ScenePropertyInfo info, object? value)
        {
            if (settings == null || info == null || string.IsNullOrEmpty(key)) return false;
            if (!info.CanWriteEffective) return false;

            JsonElement? json;
            try
            {
                json = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
            }
            catch
            {
                return false;
            }

            if (!settings.Components.TryGetValue(key, out var properties) || properties == null)
            {
                properties = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
                settings.Components[key] = properties;
            }
            properties[info.Name] = json;
            return true;
        }

        /// <summary>从配置草稿读取属性值；不存在或解析失败返回 false。</summary>
        public static bool TryGet(EngineSettings settings, string key, ScenePropertyInfo info, out object? value)
        {
            value = null;
            if (settings?.Components == null || string.IsNullOrEmpty(key) || info == null) return false;
            if (!settings.Components.TryGetValue(key, out var properties) || properties == null) return false;
            if (!properties.TryGetValue(info.Name, out var json)) return false;

            try
            {
                value = SceneAssetSerializer.ValueToClr(json, info.PropertyType);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>把单个属性应用到 live 组件。</summary>
        public static bool ApplyProperty(object target, ScenePropertyInfo info, object? value)
        {
            return target != null && info != null && ScenePropertyReflection.SetValue(target, info, value);
        }

        /// <summary>用默认快照补齐目标中缺失的组件/属性，不覆盖已有值。</summary>
        public static void FillMissingDefaults(EngineSettings target, EngineSettings defaults)
        {
            if (target == null || defaults?.Components == null) return;
            target.Components ??= new Dictionary<string, Dictionary<string, JsonElement?>>(StringComparer.Ordinal);

            foreach (var (key, defaultProperties) in defaults.Components)
            {
                if (defaultProperties == null) continue;
                if (!target.Components.TryGetValue(key, out var properties) || properties == null)
                {
                    properties = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
                    target.Components[key] = properties;
                }
                foreach (var (name, value) in defaultProperties)
                {
                    if (!properties.ContainsKey(name))
                        properties[name] = value;
                }
            }
        }

        private static IEnumerable<(string Key, object Target)> EnumerateTargets(IEnumerable<object> targets)
        {
            var counters = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (object target in targets)
            {
                if (target == null) continue;
                Type type = target.GetType();
                var properties = ScenePropertyReflection.GetProperties(type);
                if (properties.Count == 0) continue;

                string baseKey = type.FullName ?? type.Name;
                counters.TryGetValue(baseKey, out int index);
                counters[baseKey] = index + 1;
                yield return (index == 0 ? baseKey : $"{baseKey}#{index}", target);
            }
        }
    }
}
