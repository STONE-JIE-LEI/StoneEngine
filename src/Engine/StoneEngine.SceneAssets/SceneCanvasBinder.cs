using StoneEngine;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Rendering.Canvas;
using StoneEngine.Rendering.Text;
using StoneEngine.Resources;
using System;
using System.Collections.Generic;
using System.Text;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 画布矢量内容绑定器：<c>CanvasNode.ShapeAssetName</c> → 资产字节 → <see cref="CanvasShapeAsset"/>
    /// → <see cref="CanvasNode.SetShapeAsset"/>。
    /// <para>
    /// 与 <c>SceneTileMapBinder</c> 同构：<b>文档/节点只存名字</b>，IO 与解析集中在这里，
    /// 编辑器与运行时共用同一条装载路径（避免"编辑器能看、Play 看不到"的两套逻辑）。
    /// </para>
    /// <para>
    /// <b>失败只降级不抛</b>：名字为空 / 资源管理器未启用 / 文件缺失 / JSON 损坏 / 字体解析失败 ——
    /// 一律写告警并把资产置空（画布退化为"只有代码绘制"），绝不让一个坏资产炸掉整个场景装载。
    /// </para>
    /// </summary>
    public static class SceneCanvasBinder
    {
        /// <summary>绑定场景内全部 <see cref="CanvasNode"/> 的矢量内容资产。</summary>
        /// <param name="game">宿主（取 <see cref="IResourceManager"/>；可为 null → 全部解绑）。</param>
        /// <param name="scene">目标场景。</param>
        /// <param name="warnings">告警收集（可选）。</param>
        public static void Bind(EngineGame? game, Scene? scene, List<string>? warnings = null)
        {
            if (scene == null) return;
            foreach (var node in Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node is CanvasNode canvas) BindOne(game, canvas, warnings, force: true);
            }
        }

        /// <summary>
        /// 绑定单个画布节点。
        /// </summary>
        /// <param name="game">宿主（取资源管理器）。</param>
        /// <param name="node">画布节点。</param>
        /// <param name="warnings">告警收集（可选）。</param>
        /// <param name="force">
        /// true = 即使已装载同一资产也重新读盘（编辑器保存后重绑用）；
        /// false = 同名已装载则直接返回（装载路径的幂等快路径）。
        /// </param>
        /// <returns>是否装载成功（名字为空也算"无需装载"，返回 false）。</returns>
        public static bool BindOne(EngineGame? game, CanvasNode node, List<string>? warnings = null, bool force = false)
        {
            if (node == null) return false;

            string? name = node.ShapeAssetName;
            if (string.IsNullOrWhiteSpace(name))
            {
                if (node.ShapeAsset != null) node.SetShapeAsset(null);
                return false;
            }

            if (!force && node.ShapeAsset != null
                && string.Equals(node.ShapeAsset.Name, name, StringComparison.Ordinal))
            {
                return true;
            }

            var rm = game?.GetService<IResourceManager>();
            if (rm == null)
            {
                warnings?.Add($"[SceneAssets] 未启用资源管理器，无法解析画布资产《{name}》");
                node.SetShapeAsset(null);
                return false;
            }

            try
            {
                // 装载与依赖注入统一走 CanvasAssetLoader（Rendering 侧），避免两处实现漂移
                var asset = StoneEngine.Rendering.Canvas.CanvasAssetLoader.Load(rm, name, warnings);
                if (asset == null)
                {
                    node.SetShapeAsset(null);
                    return false;
                }

                node.SetShapeAsset(asset);
                return true;
            }
            catch (Exception ex)
            {
                warnings?.Add($"[SceneAssets] 画布资产《{name}》装载失败（{ex.GetType().Name}: {ex.Message}）");
                node.SetShapeAsset(null);
                return false;
            }
        }

        /// <summary>
        /// 为纹理图元注入 <see cref="Texture2D"/>。
        /// <para>
        /// 失败（未登记 / 文件缺失 / 解码失败）只告警并把 <c>Texture</c> 置空 ——
        /// 图元自身会画洋红占位框，用户仍能看见它的位置与大小。
        /// </para>
        /// </summary>
        /// <param name="rm">资源管理器。</param>
        /// <param name="asset">画布资产。</param>
        /// <param name="warnings">告警收集（可选）。</param>
        public static void BindTextures(IResourceManager rm, CanvasShapeAsset asset, List<string>? warnings)
        {
            StoneEngine.Rendering.Canvas.CanvasAssetLoader.BindTextures(rm, asset, warnings);
        }


        /// <summary>为文本图元注入字体（失败回退内置字体，保证能画出来）。</summary>
        private static void BindTextFonts(IResourceManager rm, CanvasShapeAsset asset, List<string>? warnings)
        {
            StoneEngine.Rendering.Canvas.CanvasAssetLoader.BindTextFonts(rm, asset, warnings);
        }

    }
}
