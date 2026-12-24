using System;
using StoneEngine.Rendering;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// <see cref="SkeletalMeshRenderer"/> 的幂等注册器（双检锁 + try/catch 兜底，对齐
    /// <c>ParticleRendererInstaller</c> / <c>GridRendererInstaller</c> 约定）：
    /// 首次有 <see cref="SkeletonRenderer"/> 挂载/初始化时把唯一一个骨骼渲染器加入 <see cref="RenderManager.Renderers"/>。
    /// </summary>
    public static class SkeletalRendererInstaller
    {
        private static readonly object Gate = new object();
        private static bool _installed;
        private static SkeletalMeshRenderer? _instance;

        /// <summary>确保骨骼渲染器已注册到渲染管理器并返回它（game 为 null 返回 null）。</summary>
        /// <param name="game">引擎宿主（需已初始化 RenderManager）。</param>
        public static SkeletalMeshRenderer? EnsureInstalled(EngineGame? game)
        {
            if (_instance != null) return _instance;
            if (game == null) return null;
            lock (Gate)
            {
                if (_instance != null) return _instance;

                if (game.RenderManager is not RenderManager rm)
                {
                    throw new InvalidOperationException(
                        "[Skeletal] 未找到 RenderManager。请确认宿主已注册 IRenderManagerInitializer (RenderManagerInitializer)。");
                }

                var renderer = new SkeletalMeshRenderer();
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
                        System.Diagnostics.Debug.WriteLine($"[Skeletal] 骨骼渲染器注册失败，下次挂载将重试：{ex.Message}");
                    }
                }

                _instance = renderer;
                return renderer;
            }
        }
    }
}
