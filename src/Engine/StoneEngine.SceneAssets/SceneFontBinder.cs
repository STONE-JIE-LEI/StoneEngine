using System;
using System.Collections.Generic;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Rendering.Text;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 按 <c>FontName</c> + <c>FontSize</c> 做场景资产字体绑定：遍历场景节点，为带 <see cref="Text.FontName"/>
    /// 的 Text 组件从 <see cref="IResourceManager"/> 按名解析 .ttf/.otf 字节并按字号创建字体；
    /// 未指定 FontName 时注入引擎内置默认字体（供编辑器/预览场景直接显示，避免"有内容却空白"）。
    /// 未注册资源管理器 / 资源缺失时只记告警，不抛异常。
    /// <see cref="SceneAssetScene"/> 与编辑器 <c>EditorScene</c> 构建后均调用（与 SceneTextureBinder 并列）。
    /// <para>
    /// ★ <see cref="BindOne"/> 暴露"单个 Text"的绑定入口：编辑器在检查器里改 <c>FontName</c>/<c>FontSize</c>
    /// 后立即调用它重载字体（装载钩子只在场景构建时跑一次）。
    /// </para>
    /// </summary>
    public static class SceneFontBinder
    {
        /// <summary>内置默认字体缓存：<b>按字号键</b>（位图字体按字号重栅格化，不同字号不能共用实例）。</summary>
        private static readonly Dictionary<float, IFont> _builtinBySize = new();

        private static IFont GetBuiltinDefault(float size)
        {
            if (size <= 0f) size = 16f;
            if (!_builtinBySize.TryGetValue(size, out var font))
            {
                font = FontLoader.LoadBuiltinFont(size);
                _builtinBySize[size] = font;
            }
            return font;
        }

        /// <summary>绑定场景内全部 Text 组件的字体资源。</summary>
        public static void Bind(EngineGame game, Scene scene, List<string>? warnings = null)
        {
            if (scene == null) return;
            foreach (var node in Scene.EnumerateAllNodesRecursive(scene))
                foreach (var text in node.Components.GetAll<Text>())
                    BindOne(game, text, warnings);
        }

        /// <summary>
        /// 绑定单个 <see cref="Text"/> 的字体（按 <see cref="Text.FontName"/> + <see cref="Text.FontSize"/>）。
        /// </summary>
        /// <param name="game">宿主（取 <see cref="IResourceManager"/>；可为 null → 只用内置字体）。</param>
        /// <param name="text">目标文本组件。</param>
        /// <param name="warnings">告警收集（可选）。</param>
        /// <param name="force">
        /// true = <b>即使 Font 已有值也重新加载</b>（编辑器改 FontName/FontSize 时用，立即生效）；
        /// false = 只在 Font 为空时注入内置字体（装载路径，避免覆盖脚本自定义的字体）。
        /// </param>
        public static void BindOne(EngineGame? game, Text text, List<string>? warnings = null, bool force = false)
        {
            if (text == null) return;
            float size = text.FontSize > 0f ? text.FontSize : 16f;
            string? name = text.FontName;

            if (string.IsNullOrEmpty(name))
            {
                // 未指定字体：注入内置默认字体（避免 Text 渲染空白）。force 时按新字号重载。
                if (force || text.Font == null) text.Font = GetBuiltinDefault(size);
                return;
            }

            var rm = game?.GetService<IResourceManager>();
            if (rm == null)
            {
                warnings?.Add("[SceneAssets] 未启用资源管理器，无法解析字体《" + name + "》");
                if (force || text.Font == null) text.Font = GetBuiltinDefault(size);
                return;
            }

            try
            {
                var bytes = rm.Load<byte[]>(name);
                if (bytes != null && bytes.Length > 0)
                {
                    text.Font = FontLoader.LoadTtfBytes(bytes, size);
                    return;
                }
            }
            catch (Exception ex)
            {
                warnings?.Add($"[SceneAssets] 字体资源《{name}》解析失败（{ex.GetType().Name}: {ex.Message}）");
            }
            // 解析失败 / 空资源：回退内置字体，保证预览可见
            text.Font = GetBuiltinDefault(size);
        }
    }
}
