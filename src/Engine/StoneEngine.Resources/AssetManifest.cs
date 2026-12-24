using System;
using System.Collections.Generic;
using System.IO;
using StoneEngine.Core;

namespace StoneEngine.Resources
{
    /// <summary>资产清单条目（JSON 反序列化模型）：name/type/uri。</summary>
    public sealed class AssetManifestEntry
    {
        /// <summary>资产名（注册键）。</summary>
        public string name { get; set; }

        /// <summary>类型别名（映射到具体 Type，见 <see cref="ManifestParser"/>）。</summary>
        public string type { get; set; }

        /// <summary>资源标识符（文件相对/绝对路径或 res:// 协议）。</summary>
        public string uri { get; set; }
    }

    /// <summary>资产清单（JSON 反序列化模型）：basePath + 资产列表。</summary>
    public sealed class AssetManifest
    {
        /// <summary>相对 uri 的公共基路径。</summary>
        public string basePath { get; set; }

        /// <summary>资产条目列表。</summary>
        public List<AssetManifestEntry> assets { get; set; }
    }

    /// <summary>
    /// 解析可选 JSON 资产清单，把其中的 name/type/uri 注册进资源管理器。
    /// type 为别名字符串，需先通过内置映射或 <see cref="RegisterAlias"/> 注册对应 Type。
    /// </summary>
    public static class ManifestParser
    {
        private static readonly Dictionary<string, Type> _aliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Texture2D"] = typeof(Microsoft.Xna.Framework.Graphics.Texture2D),
            ["Effect"] = typeof(Microsoft.Xna.Framework.Graphics.Effect),
            ["byte[]"] = typeof(byte[]),
            ["bytes"] = typeof(byte[]),
            ["string"] = typeof(string),
            ["text"] = typeof(string),
            ["Atlas"] = typeof(Atlas),
            // AssetCatalog.WriteManifest 使用这些业务别名；统一映射为原始字节，
            // 由各模块的 Binder/装载器自行解析（音频/动画/状态机/瓦片地图/字体/着色器）。
            // ★ 旧实现只登记了上面 7 个：工程里只要有 .png 以外资产（.fx/.wav/.anim/.setmx/.ttf），
            //   整份 assets.json 会在第一个未知别名处抛异常并被静默吞掉 ⇒ Player 启动后所有资产都未注册。
            ["AudioClip"] = typeof(byte[]),
            // Video 模块启用时由模块初始化器覆盖为 typeof(VideoClip) / 加载 VideoClipLoader。
            // 这里保留 byte[] 仅作为校验器（在加载模块前先做清单预检）的已知别名兜底。
            ["VideoClip"] = typeof(byte[]),
            ["Shader"] = typeof(byte[]),
            ["Animation"] = typeof(byte[]),
            ["StateMachine"] = typeof(byte[]),
            ["Sepa"] = typeof(byte[]),
            ["TileMap"] = typeof(byte[]),
            ["Font"] = typeof(byte[]),
        };

        /// <summary>注册类型别名（供清单 type 字段使用）。</summary>
        /// <param name="alias">别名。</param>
        /// <param name="type">映射类型。</param>
        public static void RegisterAlias(string alias, Type type) => _aliases[alias] = type;

        /// <summary>解析清单 type 别名；未注册返回 false（校验器据此报错）。</summary>
        public static bool TryResolveAlias(string? alias, out Type type)
        {
            if (!string.IsNullOrWhiteSpace(alias) && _aliases.TryGetValue(alias, out var resolved))
            {
                type = resolved;
                return true;
            }
            type = typeof(object);
            return false;
        }

        /// <summary>
        /// 把清单内所有条目注册进资源管理器（按别名解析类型；相对 uri 拼接 basePath）。
        /// 未知别名只跳过并记 Debug 警告，<b>不让整份清单失效</b>（单个坏条目不应拖垮全部资产）。
        /// </summary>
        /// <param name="manifest">清单。</param>
        /// <param name="rm">资源管理器。</param>
        public static void Apply(AssetManifest manifest, IResourceManager rm)
        {
            if (manifest?.assets == null) return;
            foreach (var e in manifest.assets)
            {
                if (e == null) continue;
                if (string.IsNullOrWhiteSpace(e.type)) continue;
                if (!_aliases.TryGetValue(e.type, out var type))
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[ResourceManager] 清单中的资产类型别名 '{e.type}' 未注册，已跳过《{e.name}》。");
                    continue;
                }
                string uri = e.uri;
                if (!string.IsNullOrEmpty(manifest.basePath) && !IsAbsoluteOrRes(uri))
                    uri = manifest.basePath.TrimEnd('/') + "/" + uri.TrimStart('/');
                rm.Register(e.name, uri, type);
            }
        }

        private static bool IsAbsoluteOrRes(string uri) =>
            uri.StartsWith("res://", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("res:", StringComparison.OrdinalIgnoreCase) ||
            Path.IsPathRooted(uri);
    }
}
