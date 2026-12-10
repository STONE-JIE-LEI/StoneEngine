using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Rendering.Sprites;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 按 <c>TextureName</c> 做场景资产纹理绑定：遍历场景节点，为带 <see cref="Sprite.TextureName"/>
    /// 的 Sprite 从 <see cref="IResourceManager"/> 按名解析 <see cref="Texture2D"/> 并赋给
    /// <see cref="Sprite.Texture"/>。未注册资源管理器 / 资源缺失时只记告警，不抛异常。
    /// <see cref="SceneAssetScene"/> 与编辑器 <c>EditorScene</c> 构建后均调用，保证运行/预览看到真实纹理。
    /// </summary>
    public static class SceneTextureBinder
    {
        /// <summary>
        /// 解析单个材质纹理槽的资源名并绑定（空名跳过 = 该槽未指定）。
        /// 与 <see cref="Sprite.TextureName"/> 走同一条通道（<c>IResourceManager.Load&lt;Texture2D&gt;</c>），
        /// 因此不会出现"主贴图能加载、法线贴图却走另一套"的分叉。
        /// </summary>
        private static void BindMaterialSlot(IResourceManager rm, Sprite sprite, string? assetName,
            Sprite.MaterialTextureSlot slot, List<string>? warnings)
        {
            if (string.IsNullOrEmpty(assetName)) return;
            try
            {
                sprite.SetMaterialTexture(slot, rm.Load<Texture2D>(assetName));
            }
            catch (Exception ex)
            {
                warnings?.Add($"[SceneAssets] 材质纹理[{(int)slot}]《{assetName}》解析失败" +
                              $"（{ex.GetType().Name}: {ex.Message}）");
            }
        }

        /// <summary>绑定场景内全部 Sprite 的纹理资源（幂等：重复绑定只做缓存命中加载）。</summary>
        public static void Bind(EngineGame game, Scene scene, List<string>? warnings = null)
        {
            var rm = game.GetService<IResourceManager>();
            if (rm == null || scene == null) return; // 未启用资源管理器时静默跳过

            foreach (var node in Scene.EnumerateAllNodesRecursive(scene))
            {
                foreach (var sprite in node.Components.GetAll<Sprite>())
                {
                    // —— 主纹理：仅在指定了 TextureName 时装载 ——
                    //   ★ 注意：**不能**用"有没有主纹理"来决定后面是否绑定材质 ——
                    //     Animator 驱动的 Sprite 通常没有 TextureName（纹理由 .anim 帧提供）。
                    string? name = sprite.TextureName;
                    if (!string.IsNullOrEmpty(name))
                    {
                        try
                        {
                            sprite.Texture = rm.Load<Texture2D>(name);
                        }
                        catch (Exception ex)
                        {
                            warnings?.Add($"[SceneAssets] 纹理资源《{name}》解析失败（{ex.GetType().Name}: {ex.Message}）");
                        }
                    }

                    // ★ 材质纹理槽与材质着色器绑定**独立于主纹理**。
                    //   此前它们位于 `TextureName` 非空门控之内（原实现直接在空名时 continue）⇒
                    //   无 TextureName 的 Animator 精灵在 Play 重建后拿不到材质/着色器，
                    //   表现为"编辑态正常、Play 后着色器失效，需手动重设引用才恢复"（已报并修复）。
                    // —— 材质纹理槽（内联在 Sprite 上）——
                    BindMaterialSlot(rm, sprite, sprite.MaterialMainTextureName,
                        Sprite.MaterialTextureSlot.Main, warnings);
                    BindMaterialSlot(rm, sprite, sprite.MaterialNormalMapName,
                        Sprite.MaterialTextureSlot.Normal, warnings);
                    BindMaterialSlot(rm, sprite, sprite.MaterialEmissiveMapName,
                        Sprite.MaterialTextureSlot.Emissive, warnings);

                    // —— 材质着色器：按名加载<b>编译产物</b> .mgfxo（缺失/失败由 ShaderLibrary 显式告警）——
                    //   搜索根由宿主设置（编辑器在 RefreshCatalog 里设成工程 Content + 运行目录 Content）。
                    if (!string.IsNullOrEmpty(sprite.MaterialShaderName))
                    {
                        var shader = StoneEngine.Rendering.Shader.ShaderLibrary.Get(
                            game.GraphicsDevice, sprite.MaterialShaderName);
                        if (shader != null) sprite.SetMaterialShader(shader);
                        else warnings?.Add(
                            $"[SceneAssets] 着色器《{sprite.MaterialShaderName}》未能加载（详见 ShaderLibrary.Warnings）");
                    }
                }

                foreach (var text in node.Components.GetAll<StoneEngine.Rendering.Text.Text>())
                {
                    // —— Text 材质：与 Sprite 同一条 IResourceManager 通道（主贴图槽 + 着色器）。
                    //    Text 无 Normal/Emissive 槽（不参与法线/自发光烘焙管线，见 Text 材质区注释）。
                    BindTextMaterialSlot(rm, text, text.MaterialMainTextureName,
                        StoneEngine.Rendering.Text.Text.MaterialTextureSlot.Main, warnings);

                    if (!string.IsNullOrEmpty(text.MaterialShaderName))
                    {
                        var textShader = StoneEngine.Rendering.Shader.ShaderLibrary.Get(
                            game.GraphicsDevice, text.MaterialShaderName);
                        if (textShader != null) text.SetMaterialShader(textShader);
                        else warnings?.Add(
                            $"[SceneAssets] Text 着色器《{text.MaterialShaderName}》未能加载（详见 ShaderLibrary.Warnings）");
                    }
                }
            }
        }

        /// <summary>解析 Text 材质纹理槽的资源名并绑定（空名跳过 = 该槽未指定）。</summary>
        private static void BindTextMaterialSlot(IResourceManager rm, StoneEngine.Rendering.Text.Text text,
            string? assetName, StoneEngine.Rendering.Text.Text.MaterialTextureSlot slot, List<string>? warnings)
        {
            if (string.IsNullOrEmpty(assetName)) return;
            try
            {
                text.SetMaterialTexture(slot, rm.Load<Texture2D>(assetName));
            }
            catch (Exception ex)
            {
                warnings?.Add($"[SceneAssets] Text 材质纹理[{(int)slot}]《{assetName}》解析失败" +
                              $"（{ex.GetType().Name}: {ex.Message}）");
            }
        }
    }
}