using System;
using System.Collections.Generic;
using System.Text.Json;

namespace StoneEngine.Core
{
    /// <summary>后处理效果条目的种类稳定键（写入工程/game.json，不要随意改名）。</summary>
    public static class PostProcessingEffectKinds
    {
        /// <summary>引擎内置 Bloom。</summary>
        public const string Bloom = "builtin.bloom";

        /// <summary>引擎内置 Color Grading。</summary>
        public const string ColorGrading = "builtin.colorGrading";

        /// <summary>用户自定义 .ppef 效果。</summary>
        public const string Ppef = "ppef";
    }

    /// <summary>
    /// 工程级后处理链配置（编辑器保存到 .smgproj；F5 写入 game.json）。
    /// <para>
    /// 这是<b>运行时配置</b>，不是效果定义：内置效果按 <see cref="PostProcessingEffectEntry.Kind"/> 识别，
    /// 自定义效果通过 <see cref="PostProcessingEffectEntry.Asset"/> 引用 Content 下的 .ppef 文件。
    /// </para>
    /// </summary>
    public sealed class PostProcessingSettings
    {
        /// <summary>配置格式版本；读取方忽略未知字段。</summary>
        public int Version { get; set; } = 1;

        /// <summary>后处理链（顺序由 <see cref="PostProcessingEffectEntry.Order"/> 决定）。</summary>
        public List<PostProcessingEffectEntry> Effects { get; set; } = new();

        /// <summary>深拷贝（工程切换/预览快照时不共享引用）。</summary>
        public PostProcessingSettings Clone()
        {
            var clone = new PostProcessingSettings { Version = Version };
            foreach (var entry in Effects)
                clone.Effects.Add(entry?.Clone() ?? new PostProcessingEffectEntry());
            return clone;
        }
    }

    /// <summary>一条后处理效果配置：内置效果参数或 .ppef 引用 + 覆盖参数。</summary>
    public sealed class PostProcessingEffectEntry
    {
        /// <summary>效果种类：<see cref="PostProcessingEffectKinds"/>。</summary>
        public string Kind { get; set; } = PostProcessingEffectKinds.Bloom;

        /// <summary>.ppef 资产名（相对 Content、去扩展名；仅 Kind=ppef 使用）。</summary>
        public string Asset { get; set; } = string.Empty;

        /// <summary>是否启用。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>链内顺序（升序）。</summary>
        public int Order { get; set; }

        /// <summary>
        /// 参数覆盖：内置效果用固定键（如 Bloom 的 threshold/intensity/radius/quality），
        /// .ppef 用参数名。值为 JSON 原生类型，便于跨工程/存档读写。
        /// </summary>
        public Dictionary<string, JsonElement?> Parameters { get; set; }
            = new(StringComparer.Ordinal);

        /// <summary>深拷贝。</summary>
        public PostProcessingEffectEntry Clone()
        {
            var clone = new PostProcessingEffectEntry
            {
                Kind = Kind,
                Asset = Asset,
                Enabled = Enabled,
                Order = Order,
                Parameters = new Dictionary<string, JsonElement?>(StringComparer.Ordinal),
            };
            foreach (var (key, value) in Parameters)
                clone.Parameters[key] = value;
            return clone;
        }
    }
}
