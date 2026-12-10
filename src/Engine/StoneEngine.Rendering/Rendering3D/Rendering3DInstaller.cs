using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Rendering;
using System;

namespace StoneEngine.Rendering.Rendering3D
{
    /// <summary>
    /// 通用 3D 渲染器 <see cref="Renderer3D"/> 的幂等注册器（对齐 <see cref="Tilemap.GridRendererInstaller"/> 模式）。
    /// 首次有 <see cref="Camera3D"/> 挂载时，把唯一一个 3D 渲染器加入
    /// <see cref="RenderManager.Renderers"/>（RendererCollection 重复类型会抛异常，
    /// 故用标志 + try/catch 兜底幂等；双检锁，任一线程只执行一次）。
    /// <para>
    /// 这是「非侵入式接入」的关键：引擎 <see cref="RenderManager"/> 构造函数一行不改，
    /// 新渲染能力由使用方按需 Add，未使用 Camera3D 的游戏完全感知不到它的存在。
    /// </para>
    /// </summary>
    public static class Rendering3DInstaller
    {
        private static readonly object _gate = new object();
        private static bool _installed;
        private static Renderer3D? _instance;

        /// <summary>确保 3D 渲染器已注册到渲染管理器并返回它。</summary>
        /// <param name="game">引擎宿主（需已初始化 RenderManager）。</param>
        /// <returns>3D 渲染器实例；game 为 null 返回 null。</returns>
        public static Renderer3D? EnsureInstalled(EngineGame? game)
        {
            if (_instance != null) return _instance;
            if (game == null) return null;
            lock (_gate)
            {
                if (_instance != null) return _instance;

                if (game.RenderManager is not RenderManager rm)
                {
                    throw new InvalidOperationException(
                        "[Camera3D] 未找到 RenderManager。请确认游戏构造函数已注册 IRenderManagerInitializer (RenderManagerInitializer)。");
                }

                var renderer = new Renderer3D(EngineGame.SpriteBatch);
                if (!_installed)
                {
                    try
                    {
                        rm.Renderers.Add(renderer);
                        _installed = true;
                    }
                    catch (InvalidOperationException)
                    {
                        // 集合已含同类型渲染器（其它代码已注册）→ 视为已安装。
                        _installed = true;
                    }
                    catch (Exception ex)
                    {
                        // 注册失败：保留标志 false，允许下次挂载重试。
                        System.Diagnostics.Debug.WriteLine($"[Camera3D] 渲染器注册失败，下次挂载将重试：{ex.Message}");
                    }
                }
                _instance = renderer;
                return renderer;
            }
        }
    }
}
