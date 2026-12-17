using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Setmx;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 按 <see cref="TileMapRenderer.MapAssetName"/> 做场景资产瓦片地图绑定：遍历场景节点，
    /// 为 TileMap 节点上的 <see cref="TileMapRenderer"/> 从 <see cref="IResourceManager"/> 按名取
    /// <c>.setmx</c> 字节 → <see cref="SetmxMapLoader"/> 构造 <see cref="TileMapData"/> →
    /// <c>TileMap.SetData(...)</c>（随后渲染器经 <c>DataChanged</c> 自动重装瓦片集纹理）。
    /// <para>
    /// 与 <c>SceneTextureBinder</c> / <c>SceneFontBinder</c> / <c>SceneAnimationBinder</c>
    /// 并列：<b>文档只存名字，IO 与解析集中在绑定器</b>。未启用资源管理器 / 资源缺失时只记告警，不抛异常。
    /// </para>
    /// <para>
    /// 编辑器把"必备组件"（<see cref="TileMapRenderer"/>）写进 .scene.json 后，如果没有本绑定器，
    /// TileMap 节点就只是"有个渲染器但没有任何地图数据"——检查器里能选地图却什么也不会发生。
    /// </para>
    /// <para>
    /// ★ task-7 模块解耦：本文件从 <c>StoneEngine.SceneAssets</c> 迁入 <c>StoneEngine.Tilemap</c>
    /// （保留原 namespace）；由 Tilemap 模块的 <c>IEngineModule.OnSceneInitialized</c> 调用。
    /// </para>
    /// </summary>
    public static class SceneTileMapBinder
    {
        /// <summary>
        /// 绑定场景内全部 TileMap 节点的地图资产。
        /// 幂等：重复调用只是重新 <c>SetData</c>（渲染器会重装瓦片集纹理）。
        /// </summary>
        /// <param name="game">引擎实例（取 <see cref="IResourceManager"/> 与 GraphicsDevice）。</param>
        /// <param name="scene">目标场景。</param>
        /// <param name="warnings">可选告警收集（资源缺失/格式错误时不中断装配）。</param>
        public static void Bind(EngineGame game, Scene scene, List<string>? warnings = null)
        {
            var rm = game?.GetService<IResourceManager>();
            if (rm == null || scene == null) return;

            // ★ 快照节点列表：SetData 会触发集合/事件变更（与 SceneAnimationBinder 同款防护）
            foreach (var node in Scene.EnumerateAllNodesRecursive(scene).ToList())
            {
                if (node is not TileMap tileMap) continue;
                BindOne(game, rm, tileMap, warnings);
            }
        }

        /// <summary>绑定单个 TileMap 节点（检查器改完「地图数据」即时生效走这条）。</summary>
        /// <param name="game">引擎实例。</param>
        /// <param name="tileMap">目标 TileMap 节点。</param>
        /// <param name="warnings">可选告警收集。</param>
        public static void BindOne(EngineGame game, TileMap tileMap, List<string>? warnings = null)
        {
            var rm = game?.GetService<IResourceManager>();
            if (rm == null || tileMap == null) return;
            BindOne(game, rm, tileMap, warnings);
        }

        private static void BindOne(EngineGame game, IResourceManager rm, TileMap tileMap,
            List<string>? warnings)
        {
            // ★ 地图数据是**节点自身**的属性（TileMap.MapAssetName），不在渲染组件上 ——
            //   "地图数据"属于节点语义，放到 TileMapRenderer 会让节点语义漏进组件。
            string? name = tileMap.MapAssetName;
            if (string.IsNullOrWhiteSpace(name)) return;

            try
            {
                // .setmx 经 AssetCatalog 以 byte[] 注册（与 .anim / 字体同款"原始字节建档"）
                byte[] raw = rm.Load<byte[]>(name!);
                var ctx = new ResourceContext
                {
                    // ★ 形如 "maps/level1.setmx"：SetmxMapLoader 会把 Uri/BaseDirectory 记进 TileMapData，
                    //   分块流式模式据此重新打开源文件读块 ⇒ 必须是"ResourceHelper 能解析出来的路径"。
                    Uri = WithSetmxExtension(name!),
                    BaseDirectory = ContentBaseDirectory(game),
                    GraphicsDevice = game?.GraphicsDevice,
                };
                var data = new SetmxMapLoader().Construct(raw, ctx);
                tileMap.SetData(data);
            }
            catch (Exception ex)
            {
                warnings?.Add($"[SceneAssets] 瓦片地图《{name}》装载失败（{ex.GetType().Name}: {ex.Message}）");
                System.Diagnostics.Debug.WriteLine($"[SceneTileMapBinder] 装载失败《{name}》：{ex.Message}");
            }
        }

        /// <summary>补 <c>.setmx</c> 扩展名（资产目录里存的是"相对路径去扩展名"）。</summary>
        private static string WithSetmxExtension(string name) =>
            name.EndsWith(".setmx", StringComparison.OrdinalIgnoreCase) ? name : name + ".setmx";

        /// <summary>Content 根目录（与 IResourceManager 解析相对路径的基准同源）。</summary>
        private static string ContentBaseDirectory(EngineGame? game)
        {
            string running = game?.RunningDirectory ?? string.Empty;
            return string.IsNullOrEmpty(running) ? "Content" : Path.Combine(running, "Content");
        }
    }
}
