using StoneEngine;
using StoneEngine.Rendering;
using System;

namespace StoneEngine.Particles
{
    /// <summary>
    /// <see cref="ParticleRenderer"/> 的幂等注册器。首次有 <see cref="ParticleSystem"/> 挂载时，
    /// 把唯一一个粒子渲染器加入 <see cref="RenderManager.Renderers"/>（RendererCollection 重复类型会抛异常，故用标志 + try/catch 兜底幂等）。
    /// 采用双检锁，任一线程只执行一次；对齐「外部系统注册需幂等 + 失败重试」约定。
    /// </summary>
    public static class ParticleRendererInstaller
    {
        private static readonly object _gate = new object();
        private static bool _installed;
        private static ParticleRenderer? _instance;

        /// <summary>确保粒子渲染器已注册到渲染管理器并返回它（渲染器无状态，实例谁持有皆可；实际绘制由集合中的注册实例执行）。</summary>
        /// <param name="game">引擎宿主（需已初始化 RenderManager）。</param>
        /// <returns>粒子渲染器实例。</returns>
        public static ParticleRenderer EnsureInstalled(EngineGame game)
        {
            if (_instance != null) return _instance;
            lock (_gate)
            {
                if (_instance != null) return _instance;
                if (game == null) throw new ArgumentNullException(nameof(game));

                if (game.RenderManager is not RenderManager rm)
                {
                    throw new InvalidOperationException(
                        "[ParticleSystem] 未找到 RenderManager。请确认 Demo 构造函数已注册 IRenderManagerInitializer (RenderManagerInitializer)。");
                }

                var renderer = new ParticleRenderer(EngineGame.SpriteBatch);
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
                        System.Diagnostics.Debug.WriteLine($"[ParticleSystem] 粒子渲染器注册失败，下次挂载将重试：{ex.Message}");
                    }
                }
                _instance = renderer;
                return renderer;
            }
        }
    }
}