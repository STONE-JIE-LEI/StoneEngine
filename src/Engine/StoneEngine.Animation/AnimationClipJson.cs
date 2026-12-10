using StoneEngine.Core;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Animation
{
    /// <summary>
    /// <b>.anim</b> 动画剪辑 JSON 的<b>兼容门面</b>。
    /// <para>
    /// <b>解析与构建逻辑已单点收敛到 <see cref="AnimClipDefinition"/></b>
    /// （version 2 格式：<c>sepa</c> region 引用 + 时序元数据 + 内联帧兼容）；
    /// 本类仅保留既有 API（<see cref="Animator.LoadClipJson"/> 与自检使用）作薄委托——
    /// 禁止在此新增第二份解析（踩过的「分派/解析漂移」教训：两条路径行为不一致）。
    /// </para>
    /// </summary>
    public static class AnimationClipJson
    {
        /// <summary>从 JSON 文本解析动画剪辑。返回 null 表示结构不可用（缺 frames 等），详见 warnings。</summary>
        public static AnimationClip? LoadFromJson(string json, string fallbackName, IResourceManager? rm, List<string>? warnings = null)
            => AnimClipDefinition.LoadFromJson(json, fallbackName, warnings)?.ToAnimationClip(rm, warnings);

        /// <summary>从 .anim 文件解析动画剪辑（内部读文件文本后走 <see cref="LoadFromJson"/>）。</summary>
        public static AnimationClip? LoadFromFile(string path, string fallbackName, IResourceManager? rm, List<string>? warnings = null)
            => LoadFromJson(File.ReadAllText(path), fallbackName, rm, warnings);
    }
}
