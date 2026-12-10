using System.Reflection;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Core
{
    /// <summary>
    /// 加载上下文：传递给 <see cref="IAssetLoader{T}"/> 的 uri / 基目录 / 程序集 / GraphicsDevice。
    /// </summary>
    public class ResourceContext
    {
        /// <summary>资源标识符：支持文件相对/绝对路径，以及 res://Assembly/Name 与 res:Name 嵌入资源协议。</summary>
        public string Uri { get; set; }

        /// <summary>相对路径的基目录（通常为 EngineGame.RunningDirectory + "Content"）。</summary>
        public string BaseDirectory { get; set; }

        /// <summary>用于解析 res: 嵌入资源的程序集（可选）。</summary>
        public Assembly ResAssembly { get; set; }

        /// <summary>构造 GPU 对象所需的 GraphicsDevice（主线程可用）。</summary>
        public GraphicsDevice GraphicsDevice { get; set; }
    }
}
