using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using StoneEngine.Core;
using StoneEngine.Modules;
using StoneEngine.Resources;

namespace StoneEngine.Audio
{
    /// <summary>
    /// Audio 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-8 迁移：原 <c>SceneProjectGame.RegisterServices</c> 的 <see cref="IAudioSystemInitializer"/>
    /// 注册，以及 <c>SceneProjectGame.ConfigureAudioClipResolver</c>（按名解析 Content/assets.json 音频条目）
    /// 均迁入本模块；Player 不再直接引用 <c>StoneEngine.Audio</c> 类型。
    /// </para>
    /// </summary>
    public sealed class AudioEngineModule : IEngineModule
    {
        /// <inheritdoc/>
        public string Id => EngineModuleIds.Audio;

        /// <inheritdoc/>
        public int Order => 10;

        /// <inheritdoc/>
        public void RegisterServices(EngineGame game)
        {
            game.Services.AddService(typeof(IAudioSystemInitializer), new AudioSystemInitializer());
        }

        /// <inheritdoc/>
        public void OnEngineStarting(EngineGame game, IReadOnlyList<string> args)
        {
            ConfigureAudioClipResolver(game);
        }

        private static bool IsAudioFile(string uri)
        {
            string ext = Path.GetExtension(uri);
            return ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".wav", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".flac", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 构建运行期按名解析音频：读取 Content/assets.json 的音频条目（name → 绝对路径），
        /// 并回退到 Content 下同名 .mp3/.ogg/.wav/.flac。编辑器宿主已设置时不覆盖。
        /// </summary>
        private static void ConfigureAudioClipResolver(EngineGame game)
        {
            if (AudioSource.ClipUriResolver != null) return;
            string contentDir = Path.Combine(game.RunningDirectory, "Content");
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string manifestPath = Path.Combine(contentDir, "assets.json");
                if (File.Exists(manifestPath))
                {
                    var manifest = JsonSerializer.Deserialize<AssetManifest>(
                        File.ReadAllText(manifestPath));
                    foreach (var entry in manifest?.assets ?? new List<AssetManifestEntry>())
                    {
                        if (entry?.name == null || string.IsNullOrWhiteSpace(entry.uri)) continue;
                        if (!IsAudioFile(entry.uri)) continue;
                        map[entry.name] = Path.Combine(contentDir,
                            entry.uri.Replace('/', Path.DirectorySeparatorChar));
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLog.Warn("[Audio] 解析 Content/assets.json 音频条目失败：" + ex.Message);
            }

            AudioSource.ClipUriResolver = name =>
            {
                if (string.IsNullOrWhiteSpace(name)) return null;
                if (map.TryGetValue(name, out string? path) && File.Exists(path)) return path;
                foreach (string ext in new[] { ".mp3", ".ogg", ".wav", ".flac" })
                {
                    string candidate = Path.Combine(contentDir, name + ext);
                    if (File.Exists(candidate)) return candidate;
                }
                return null;
            };
            DebugLog.Info($"[Audio] 音频按名解析已启用（{map.Count} 个清单条目，Content={contentDir}）");
        }
    }

    /// <summary>Audio 模块自注册（程序集被动态加载时执行）。</summary>
    internal static class AudioEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register() => EngineModuleRegistry.Register(new AudioEngineModule());
    }
}
