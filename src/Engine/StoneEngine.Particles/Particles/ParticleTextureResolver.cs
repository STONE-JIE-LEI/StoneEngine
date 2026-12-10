using Microsoft.Xna.Framework.Graphics;
using System;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 粒子纹理解析器：把配置里的资源路径（<c>TextureUri</c>）解析为运行时的 <see cref="Texture2D"/>。
    /// 粒子模块不引用资源模块以保持依赖纯净，由宿主（游戏 / 编辑器）在启动时注入解析委托，
    /// 未注入时一律返回 null（发射器回退到模块级共享软圆纹理）。
    /// </summary>
    public static class ParticleTextureResolver
    {
        private static Func<string, Texture2D?>? _resolver;

        /// <summary>是否已注入解析委托。</summary>
        public static bool HasResolver => _resolver != null;

        /// <summary>注入解析委托（通常由宿主接到 <c>ResourceManager</c> 上；后注入者覆盖前者）。</summary>
        /// <param name="resolver">资源路径 → 纹理的解析委托；传 null 表示清除。</param>
        public static void SetResolver(Func<string, Texture2D?>? resolver)
        {
            _resolver = resolver;
        }

        /// <summary>按资源路径解析纹理；路径为空或未注入委托时返回 null。</summary>
        /// <param name="uri">资源路径。</param>
        /// <returns>纹理；解析失败返回 null。</returns>
        public static Texture2D? Resolve(string? uri)
        {
            if (string.IsNullOrEmpty(uri)) return null;
            Func<string, Texture2D?>? resolver = _resolver;
            if (resolver == null) return null;
            try
            {
                return resolver(uri);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ParticleTextureResolver] 解析纹理失败 {uri}：{ex.Message}");
                return null;
            }
        }
    }
}
